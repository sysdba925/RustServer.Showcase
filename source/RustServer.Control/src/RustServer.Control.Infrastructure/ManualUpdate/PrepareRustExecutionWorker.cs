using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Application.Processes;
using RustServer.Control.Domain.ManualUpdate;
using RustServer.Control.Domain.ReleaseApply;
using RustServer.Control.Infrastructure.ReleaseApply;
using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Infrastructure.ManualUpdate;

/// <summary>Prepares an isolated Rust workspace and draft, without Runtime or publication access.</summary>
public sealed class PrepareRustExecutionWorker(
    PrepareRustExecutionQueue queue,
    ManualUpdateOrchestrator orchestrator,
    ReleaseApplyOptions options,
    RustServerUpdateOptions steamOptions,
    ReleaseApplyFileLayout layout,
    FileReleaseWorkspace workspaces,
    IProcessExecutor processes,
    ILogger<PrepareRustExecutionWorker> logger) : BackgroundService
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
        var steamStarted = false;
        try
        {
            var operation = await orchestrator.FindOperationAsync(id, token);
            if (operation is not { Type: ManualUpdateOperationType.PrepareRust,
                Status: ManualUpdateOperationStatus.Queued, PreparationMode: { } mode })
            {
                return;
            }

            await orchestrator.StartAsync(id, token);
            await orchestrator.AdvanceAsync(id, PrepareRustStep.Validating,
                "Validating the verified source and preparation configuration.", 5, token);

            options.Validate();
            ReleaseFileSafety.RequireDisjoint(options.RuntimeRoot, options.WorkspaceRoot);
            ReleaseFileSafety.RequireDisjoint(options.RuntimeRoot, options.CacheRoot);

            var workflow = await orchestrator.ReadStateAsync(token);
            var source = workflow.SourceRelease ??
                throw new InvalidDataException("CheckSource has not provided a verified Rust archive.");
            var installedPath = Path.Combine(options.StateRoot, "installed-release.json");
            await using var installedStream = File.OpenRead(installedPath);
            var installed = await JsonSerializer.DeserializeAsync<FileReleaseApplyCommitter.InstalledRelease>(
                installedStream, cancellationToken: token);
            var release = installed?.Release ??
                throw new InvalidDataException("The installed published Release record is missing.");

            if (release.ReleaseId != source.ReleaseId || release.RustBuildId != source.RustBuildId ||
                !string.Equals(
                    Path.GetFullPath(source.CleanRustArchiveReference),
                    Path.GetFullPath(layout.CachedArchive(release.ReleaseId, release.RustArchive.FileName)),
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                throw new InvalidDataException("The verified source no longer matches the installed Release.");
            }

            await orchestrator.AppendLogAsync(id,
                $"Validated source Release '{source.ReleaseId}', Rust build '{source.RustBuildId}'.", token);
            await orchestrator.AdvanceAsync(id, PrepareRustStep.RestoringWorkspace,
                "Restoring the verified clean Rust archive to a separate workspace.", 20, token);
            var workspace = await workspaces.PrepareRustAsync(
                id, source.CleanRustArchiveReference, release.RustArchive, token);
            await orchestrator.AppendLogAsync(id, $"Rust workspace restored: {workspace}", token);

            string buildId;
            if (mode == ManualUpdatePreparationMode.SteamCMD)
            {
                await orchestrator.AdvanceAsync(id, PrepareRustStep.UpdatingWithSteamCMD,
                    "Running SteamCMD only against the prepared workspace.", 40, token);
                if (string.IsNullOrWhiteSpace(steamOptions.SteamCmdComposePath))
                {
                    throw new ArgumentException("RustServerUpdate:SteamCmdComposePath is required.");
                }

                // UID 1000 is the SteamCMD image user used by the existing
                // Docker staging convention. Grant it rwX only on this workspace,
                // while the setgid group permissions keep files accessible to Control.
                ManualUpdateStagingDirectory.PrepareSteamCmdWorkspace(options, workspace);
                if (!OperatingSystem.IsWindows())
                {
                    var acl = await processes.ExecuteAsync(
                        new ProcessExecutionRequest("setfacl",
                            ["-R", "-m", "u:1000:rwX", workspace]), token);
                    if (acl.ExitCode != 0)
                    {
                        throw new IOException("Could not grant the SteamCMD container access to the isolated workspace.");
                    }
                }

                steamStarted = true;
                var steamCmdRequest = new ProcessExecutionRequest(
                    "docker",
                    ["compose", "-f", steamOptions.SteamCmdComposePath, "run", "--rm", "steamcmd"],
                    new Dictionary<string, string> { ["RUST_SERVER_PATH"] = workspace });
                var execution = await processes.ExecuteAsync(steamCmdRequest, token);
                await RecordSteamOutputAsync(id, execution, token);

                // SteamCMD can return code 8 after updating and restarting itself.
                // The Platform Compose volumes preserve its updated installation.
                // Retry this isolated, idempotent staging operation once, and only
                // when SteamCMD explicitly reported its own restart.
                if (execution.ExitCode == 8 &&
                    (execution.StdOut.Contains("Restarting steamcmd by request",
                         StringComparison.OrdinalIgnoreCase) ||
                     execution.StdErr.Contains("Restarting steamcmd by request",
                         StringComparison.OrdinalIgnoreCase)))
                {
                    await orchestrator.AppendLogAsync(id,
                        "SteamCMD self-update restart detected; retrying once.", token);
                    execution = await processes.ExecuteAsync(steamCmdRequest, token);
                    await RecordSteamOutputAsync(id, execution, token);
                }

                if (execution.ExitCode != 0)
                {
                    throw new InvalidOperationException($"SteamCMD exited with code {execution.ExitCode}.");
                }

                ReleaseFileSafety.RejectLinksRecursive(workspace);
                buildId = await ReadSteamBuildIdAsync(workspace, token);
                await orchestrator.AppendLogAsync(id, $"SteamCMD prepared Rust build '{buildId}'.", token);

                // SteamCMD manifests/cache are not game files for the draft or future ApplyRust.
                var steamApps = Path.Combine(workspace, "steamapps");
                if (Directory.Exists(steamApps))
                {
                    ReleaseFileSafety.RejectLinksRecursive(steamApps);
                    Directory.Delete(steamApps, recursive: true);
                }

                steamStarted = false;
            }
            else
            {
                await orchestrator.AdvanceAsync(id, PrepareRustStep.ReusingCurrentRust,
                    "Reusing the verified source build; SteamCMD is not run.", 40, token);
                buildId = source.RustBuildId;
                await orchestrator.AppendLogAsync(id, $"Reused verified Rust build '{buildId}'.", token);
            }

            await orchestrator.AdvanceAsync(id, PrepareRustStep.CreatingRustDraft,
                "Creating a clean Rust draft ZIP.", 65, token);
            var draft = await CreateDraftAsync(id, workspace, token);
            await orchestrator.AppendLogAsync(id,
                $"Rust Draft: {draft.Reference}; {draft.SizeBytes} bytes; SHA-256 {draft.Sha256}.", token);
            await orchestrator.AdvanceAsync(id, PrepareRustStep.Verifying,
                "Verifying the draft checksum, size and prepared workspace.", 90, token);

            if (!Directory.Exists(workspace) ||
                !await FileReleaseArchiveCache.VerifyAsync(draft.Reference,
                    new ReleaseArchive("rust.zip", draft.Sha256, draft.SizeBytes), token))
            {
                throw new InvalidDataException("Prepared Rust draft failed integrity verification.");
            }

            await orchestrator.ReportProgressAsync(id, "Rust Workspace and Draft verified.", 100, token);
            await orchestrator.CompleteAsync(id, new PrepareRustResult(mode, buildId, workspace, draft), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Startup recovery marks unfinished work Interrupted; never automatically rerun SteamCMD.
            logger.LogInformation("PrepareRust {OperationId} interrupted by shutdown.", id);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "PrepareRust {OperationId} failed.", id);
            var error = new ManualUpdateError(
                steamStarted ? "SteamCmdFailed"
                : exception is InvalidDataException ? "InvalidRustSourceOrDraft"
                : exception is ArgumentException ? "ConfigurationInvalid"
                : "PrepareRustFailed",
                exception.Message);

            try
            {
                var active = await orchestrator.FindOperationAsync(id, CancellationToken.None);
                if (active is { Status: ManualUpdateOperationStatus.Running })
                {
                    await orchestrator.AppendLogAsync(id,
                        $"PrepareRust failed: {error.Code}: {error.Message}", CancellationToken.None);
                }

                if (active is { Status: ManualUpdateOperationStatus.Running or ManualUpdateOperationStatus.Queued })
                {
                    await orchestrator.FailAsync(id, error, requiresReconciliation: false,
                        cancellationToken: CancellationToken.None);
                }
            }
            catch (Exception persistence)
            {
                logger.LogError(persistence, "Could not persist failure for PrepareRust {OperationId}.", id);
            }
        }
    }

    private const int MaxSteamLogLinesPerStream = 80;

    private async Task RecordSteamOutputAsync(
        Guid id, ProcessExecutionResult execution, CancellationToken token)
    {
        // Keep the diagnostic tail, not just the first progress lines: SteamCMD can
        // fail after downloading and restarting itself. Bound persisted history and
        // redact credential-bearing lines before writing to durable operation state.
        await RecordAsync("stdout", execution.StdOut);
        await RecordAsync("stderr", execution.StdErr);

        async Task RecordAsync(string stream, string output)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var safeLines = new List<string>();

            foreach (var line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0 ||
                    trimmed.Contains("password", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Contains("token", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Contains("authorization", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Contains("steam guard", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Contains("api_key", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Contains("apikey", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Contains("bearer", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var bounded = trimmed[..Math.Min(trimmed.Length, 240)];
                if (seen.Add(bounded))
                {
                    safeLines.Add(bounded);
                }
            }

            var skipped = Math.Max(0, safeLines.Count - MaxSteamLogLinesPerStream);
            if (skipped > 0)
            {
                await orchestrator.AppendLogAsync(id,
                    $"SteamCMD {stream}: [{skipped} earlier diagnostic lines omitted]", token);
            }

            foreach (var line in safeLines.Skip(skipped))
            {
                await orchestrator.AppendLogAsync(id, $"SteamCMD {stream}: {line}", token);
            }
        }
    }

    private static async Task<string> ReadSteamBuildIdAsync(string workspace, CancellationToken token)
    {
        var manifest = Path.Combine(workspace, "steamapps", "appmanifest_258550.acf");
        var contents = await File.ReadAllTextAsync(manifest, token);
        var match = Regex.Match(contents, @"""buildid""\s+""([0-9]+)""", RegexOptions.IgnoreCase);
        if (!match.Success || !ulong.TryParse(match.Groups[1].Value, out var build) || build == 0)
        {
            throw new InvalidDataException("SteamCMD did not record a valid Rust build ID.");
        }

        return match.Groups[1].Value;
    }

    private async Task<ManualUpdateDraftArtifact> CreateDraftAsync(
        Guid id, string workspace, CancellationToken token)
    {
        ReleaseFileSafety.RejectLinksRecursive(workspace);
        if (!Directory.EnumerateFiles(workspace, "*", SearchOption.AllDirectories).Any())
        {
            throw new InvalidDataException("The Rust workspace contains no files.");
        }

        var directory = Path.Combine(options.CacheRoot, "manual-update-drafts", id.ToString("N"));
        Directory.CreateDirectory(directory);
        var archivePath = Path.Combine(directory, "rust.zip");
        if (File.Exists(archivePath))
        {
            throw new IOException("The operation's Rust Draft already exists.");
        }

        var temporary = archivePath + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            ZipFile.CreateFromDirectory(workspace, temporary, CompressionLevel.Optimal, includeBaseDirectory: false);
            token.ThrowIfCancellationRequested();

            long size;
            string checksum;
            await using (var stream = new FileStream(
                temporary, FileMode.Open, FileAccess.Read, FileShare.Read,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                size = stream.Length;
                checksum = Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
            }

            if (size <= 0)
            {
                throw new InvalidDataException("Created Rust Draft is empty.");
            }

            File.Move(temporary, archivePath);
            return new ManualUpdateDraftArtifact(archivePath, checksum, size);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }
}
