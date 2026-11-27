using RustServer.Plugins.Features.PluginManagement.Baseline;
using RustServer.Plugins.Features.PluginManagement.Guards;
using RustServer.Plugins.Features.PluginManagement.LocalGit;
using RustServer.Plugins.Features.PluginManagement.Models;
using RustServer.Plugins.Features.PluginManagement.Models.Git;
using RustServer.Plugins.Features.PluginManagement.Models.Operations;
using RustServer.Plugins.Features.PluginManagement.Operations;
using RustServer.Plugins.Features.PluginManagement.Runtime;
using RustServer.Plugins.Infrastructure.EnvironmentState;

namespace RustServer.Plugins.Features.PluginManagement.Commands.UploadPluginScript;

/// <summary>
/// Replaces ONE existing, clean, baseline-tracked physical Oxide .cs file.
/// No Git, Baseline, RCON, plugin reload or process lifecycle mutation.
/// Operator must review Runtime Diff and explicitly Commit + Push afterwards.
/// </summary>
public sealed class UploadPluginScriptHandler(
    IExclusiveMutationGuard mutationGuard,
    IEnvironmentStore environments,
    IBaselineStore baselines,
    ILocalGit localGit,
    IRuntimeFiles runtime,
    IPluginRuntimeFiles plugins,
    IOperationReports reports,
    ILogger<UploadPluginScriptHandler> logger)
{
    public async Task<UploadPluginScriptResult> HandleAsync(
        ManagedFile file,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken)
    {
        var lease = mutationGuard.TryAcquire();
        if (lease is null)
        {
            return UploadPluginScriptResult.Rejected(
                "OperationInProgress", "Another PluginManagement mutation is in progress.");
        }

        await using (lease)
        {
            var environment = await environments.GetAsync(cancellationToken);
            if (environment != PluginEnvironment.Staging)
            {
                return UploadPluginScriptResult.Rejected(
                    "UploadNotAllowed", "Script upload is available only in Staging + Development.");
            }

            var baseline = await baselines.GetAsync(cancellationToken);
            if (baseline is null)
            {
                return UploadPluginScriptResult.Rejected(
                    "BaselineNotInitialized", "Apply Development once before uploading an existing plugin script.");
            }

            if (baseline.Source.Kind != SourceKind.Development ||
                baseline.Environment != PluginEnvironment.Staging)
            {
                return UploadPluginScriptResult.Rejected(
                    "UploadNotAllowed", "The applied Baseline must be Staging + Development.");
            }

            PluginFileState state;
            try
            {
                state = await plugins.GetPluginStateAsync(file, cancellationToken);
            }
            catch (Exception exception) when (exception is RuntimeFilesException or IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(exception, "Script upload failed to read Runtime placement. Path={Path}", file.RuntimeRelativePath);
                return UploadPluginScriptResult.Rejected(
                    "RuntimeUnavailable", "Runtime plugin placement is unavailable or unsafe.");
            }

            if (state == PluginFileState.Conflict)
            {
                return UploadPluginScriptResult.Rejected(
                    "PluginFileConflict", "Conflicting .cs and .cs.disabled variants exist.", "conflict");
            }

            if (state == PluginFileState.Missing)
            {
                return UploadPluginScriptResult.Rejected(
                    "PluginNotInstalled", "The selected plugin file does not exist.");
            }

            var placement = state == PluginFileState.Enabled ? "enabled" : "disabled";
            byte[] before;
            byte[] baselineContent;
            try
            {
                // Reject files that cannot be reviewed and committed through existing managed Git flow.
                var tracked = await localGit.ListFilesAtCommitAsync(
                    RepositoryId.Plugins, baseline.PluginsCommit, cancellationToken);
                if (!tracked.Contains(file.RepositoryRelativePath, StringComparer.Ordinal))
                {
                    return UploadPluginScriptResult.Rejected(
                        "PluginNotManaged", "The selected plugin is not present in the applied Plugins Baseline.", placement);
                }

                var ignored = await localGit.GetIgnoredPathsAsync(
                    RepositoryId.Plugins, [file.RepositoryRelativePath], cancellationToken);
                if (ignored.Contains(file.RepositoryRelativePath))
                {
                    return UploadPluginScriptResult.Rejected(
                        "PluginNotManaged", "Git ignores this plugin; it cannot be committed safely.", placement);
                }

                baselineContent = await localGit.ReadFileAtCommitAsync(
                    RepositoryId.Plugins, baseline.PluginsCommit, file.RepositoryRelativePath, cancellationToken);
            }
            catch (LocalGitException exception)
            {
                logger.LogWarning(exception, "Cannot validate Plugins Git Baseline for upload. Path={Path}", file.RuntimeRelativePath);
                return UploadPluginScriptResult.Rejected(
                    "BaselineGitObjectUnavailable", "Plugins Git Baseline could not be read.", placement);
            }

            try
            {
                before = await runtime.ReadAsync(file, cancellationToken);
            }
            catch (Exception exception) when (exception is RuntimeFilesException or IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(exception, "Cannot read installed plugin bytes. Path={Path}", file.RuntimeRelativePath);
                return UploadPluginScriptResult.Rejected(
                    "RuntimeUnavailable", "Existing Runtime plugin cannot be read safely.", placement);
            }

            if (!before.AsSpan().SequenceEqual(baselineContent))
            {
                return UploadPluginScriptResult.Rejected(
                    "RuntimeAlreadyModified",
                    "The script differs from Baseline. Review/Commit/Revert the existing Runtime changes first.",
                    placement);
            }

            var report = reports.Begin(
                OperationType.UploadPluginScript, baseline.Source,
                ["validate", "writeRuntime"], initialPhase: "validate");
            report.SetFinalBaseline(baseline, baseline);
            report.CompleteStep("validate");

            var changed = !before.AsSpan().SequenceEqual(content.Span);
            if (!changed)
            {
                report.CompleteStep("writeRuntime");
                report.Succeed();
                return new UploadPluginScriptResult(true, placement, false, report.Id.Value.ToString());
            }

            report.SetPhase("writeRuntime");
            try
            {
                await runtime.WriteAsync(file, content, cancellationToken);
                report.CompleteStep("writeRuntime");
                report.SetChanges([new OperationFileChange(
                    RepositoryId.Plugins, file.RuntimeRelativePath, OperationChangeKind.Modified)]);
                report.Succeed();
                logger.LogInformation("Uploaded Runtime C# script. Path={Path}, Bytes={Size}, OperationId={OperationId}",
                    file.RuntimeRelativePath, content.Length, report.Id);
                return new UploadPluginScriptResult(true, placement, true, report.Id.Value.ToString());
            }
            catch (Exception exception) when (exception is RuntimeFilesException or IOException or UnauthorizedAccessException)
            {
                report.FailStep("writeRuntime");
                report.Fail(new OperationFailure(
                    "writeRuntime", "UploadWriteFailed",
                    "Failed to write Runtime plugin. Inspect its physical state before retrying.",
                    RepositoryId.Plugins, file.RuntimeRelativePath));
                logger.LogError(exception, "Runtime script upload failed. Path={Path}, OperationId={OperationId}",
                    file.RuntimeRelativePath, report.Id);
                return new UploadPluginScriptResult(
                    false, placement, OperationId: report.Id.Value.ToString(),
                    ErrorCode: "UploadWriteFailed",
                    ErrorMessage: "Could not write the Runtime script. Inspect physical state before retrying.");
            }
        }
    }
}
