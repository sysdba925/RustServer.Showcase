using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Application.Servers;
using RustServer.Control.Domain.ManualUpdate;
using RustServer.Control.Domain.ReleaseApply;
using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Infrastructure.ManualUpdate;

/// <summary>Applies only a previously verified Rust workspace, never starting the server or SteamCMD.</summary>
public sealed class ApplyRustExecutionWorker(
    ApplyRustExecutionQueue queue,
    ManualUpdateOrchestrator orchestrator,
    ReleaseApplyOptions options,
    ReleaseApplyFileLayout layout,
    IServerControl server,
    IServerMutationLock mutationLock,
    IRustRuntimeApplier rustApplier,
    ILogger<ApplyRustExecutionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            Guid id;
            try
            {
                id = await queue.DequeueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            await RunAsync(id, stoppingToken);
        }
    }

    private async Task RunAsync(Guid id, CancellationToken token)
    {
        var runtimeMayHaveChanged = false;
        try
        {
            var operation = await orchestrator.FindOperationAsync(id, token);
            if (operation is not { Type: ManualUpdateOperationType.ApplyRust,
                Status: ManualUpdateOperationStatus.Queued })
            {
                return;
            }

            await orchestrator.StartAsync(id, token);
            await orchestrator.AdvanceAsync(id, ApplyRustStep.ValidatingStoppedRuntime,
                "Checking prepared Rust files and stopped Runtime.", 10, token);

            options.Validate();
            var snapshot = await orchestrator.ReadStateAsync(token);
            var prepared = snapshot.StageResults.PrepareRust ??
                throw new InvalidDataException("PrepareRust has not completed.");
            var prior = snapshot.OperationHistory.LastOrDefault(item =>
                item.Type == ManualUpdateOperationType.PrepareRust &&
                item.Status == ManualUpdateOperationStatus.Completed);
            if (prior is null ||
                !snapshot.CompletedStages.Contains(ManualUpdateStage.UpdateRust) ||
                !Equals(prepared, prior.Result) ||
                !string.Equals(snapshot.RustBuildId, prepared.RustBuildId, StringComparison.Ordinal) ||
                prepared.RustDraft != snapshot.Drafts.Rust ||
                !string.Equals(snapshot.PreparedRustWorkspaceReference, prepared.PreparedWorkspaceReference,
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException("Prepared Rust metadata does not match the completed preparation.");
            }

            var workspace = layout.RustWorkspace(prior.OperationId);
            var draft = Path.Combine(options.CacheRoot, "manual-update-drafts",
                prior.OperationId.ToString("N"), "rust.zip");
            if (!string.Equals(Path.GetFullPath(workspace),
                    Path.GetFullPath(prepared.PreparedWorkspaceReference), PathComparison) ||
                !string.Equals(Path.GetFullPath(draft),
                    Path.GetFullPath(prepared.RustDraft.Reference), PathComparison))
            {
                throw new InvalidDataException("Prepared Rust artifact paths do not match their operation.");
            }

            ReleaseFileSafety.RequireDisjoint(options.RuntimeRoot, workspace);
            ReleaseFileSafety.RejectLinksRecursive(workspace);
            await VerifyWorkspaceMatchesDraftAsync(workspace, draft, prepared.RustDraft, token);
            await orchestrator.AppendLogAsync(id,
                $"Verified prepared workspace and Rust Draft for build '{prepared.RustBuildId}'.", token);

            await mutationLock.ExecuteAsync(async () =>
            {
                if ((await server.GetStatusAsync(token)).IsRunning)
                {
                    throw new InvalidOperationException("Rust server must be stopped before ApplyRust.");
                }

                // Policy and every target must be checked before the first Runtime
                // write. A failure here is not a partially applied Rust build.
                await rustApplier.ValidateAsync(workspace, token);
                await orchestrator.AdvanceAsync(id, ApplyRustStep.ApplyingWorkspaceToRuntime,
                    "Applying prepared Rust files using the validated Protected Paths policy.", 40, token);
                runtimeMayHaveChanged = true;
                await rustApplier.ApplyAsync(workspace, token);

                await orchestrator.AdvanceAsync(id, ApplyRustStep.VerifyingBuild,
                    "Comparing installed Rust files with the verified prepared build.", 80, token);
                var rules = ProtectedPathRules.Load(options.ProtectedPathsFile);
                await ReleaseInstallationVerifier.VerifyRustFilesAsync(
                    options.RuntimeRoot, workspace, rules, token);
                await orchestrator.AppendLogAsync(id,
                    $"Runtime Rust files match prepared build '{prepared.RustBuildId}'.", token);
                await orchestrator.ReportProgressAsync(id,
                    "Prepared Rust build applied and verified; waiting for Oxide.", 100, token);
                await orchestrator.CompleteAsync(id,
                    new ApplyRustResult(prepared.RustBuildId), token);
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Recovery marks in-flight Runtime changes Interrupted and requires reconciliation.
            logger.LogInformation("ApplyRust {OperationId} interrupted by shutdown.", id);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "ApplyRust {OperationId} failed.", id);
            var error = new ManualUpdateError(
                exception is InvalidOperationException && !runtimeMayHaveChanged
                    ? "ServerMustBeStopped"
                    : runtimeMayHaveChanged ? "RustRuntimeApplyFailed" : "InvalidPreparedRust",
                exception.Message);

            try
            {
                var operation = await orchestrator.FindOperationAsync(id, CancellationToken.None);
                if (operation is { Status: ManualUpdateOperationStatus.Running })
                {
                    await orchestrator.AppendLogAsync(id,
                        $"ApplyRust failed: {error.Code}: {error.Message}", CancellationToken.None);
                }

                if (operation is { Status: ManualUpdateOperationStatus.Queued or ManualUpdateOperationStatus.Running })
                {
                    await orchestrator.FailAsync(id, error, runtimeMayHaveChanged,
                        CancellationToken.None);
                }
            }
            catch (Exception persistence)
            {
                logger.LogError(persistence, "Could not persist ApplyRust failure for {OperationId}.", id);
            }
        }
    }

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static async Task VerifyWorkspaceMatchesDraftAsync(
        string workspace, string draftPath, ManualUpdateDraftArtifact draft, CancellationToken token)
    {
        if (!await FileReleaseArchiveCache.VerifyAsync(
                draftPath, new ReleaseArchive("rust.zip", draft.Sha256, draft.SizeBytes), token))
        {
            throw new InvalidDataException("Prepared Rust Draft checksum or size is invalid.");
        }

        var prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspace)) +
            Path.DirectorySeparatorChar;
        var fileCount = 0;
        using var archive = ZipFile.OpenRead(draftPath);
        foreach (var entry in archive.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (entry.FullName.EndsWith('/'))
            {
                continue;
            }

            var destination = Path.GetFullPath(Path.Combine(workspace, entry.FullName));
            if (!destination.StartsWith(prefix, PathComparison) ||
                entry.FullName.Contains('\\') || entry.FullName.Contains(':') ||
                ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 ||
                !File.Exists(destination))
            {
                throw new InvalidDataException("Prepared Rust Draft contains an unsafe or missing file.");
            }

            await using var input = entry.Open();
            await using var file = File.OpenRead(destination);
            var sourceHash = await SHA256.HashDataAsync(input, token);
            var workspaceHash = await SHA256.HashDataAsync(file, token);
            if (entry.Length != file.Length ||
                !sourceHash.AsSpan().SequenceEqual(workspaceHash))
            {
                throw new InvalidDataException($"Prepared Rust file differs from Draft: '{entry.FullName}'.");
            }

            fileCount++;
        }

        if (fileCount == 0 ||
            fileCount != Directory.EnumerateFiles(workspace, "*", SearchOption.AllDirectories).Count())
        {
            throw new InvalidDataException("Prepared Rust workspace and Draft file lists do not match.");
        }
    }
}
