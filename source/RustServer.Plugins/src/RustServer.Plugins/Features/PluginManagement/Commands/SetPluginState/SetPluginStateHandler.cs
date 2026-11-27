using System.Text.RegularExpressions;
using RustServer.Plugins.Features.PluginManagement.Guards;
using RustServer.Plugins.Features.PluginManagement.Models.Operations;
using RustServer.Plugins.Features.PluginManagement.Operations;
using RustServer.Plugins.Features.PluginManagement.Runtime;

namespace RustServer.Plugins.Features.PluginManagement.Commands.SetPluginState;

/// <summary>
/// One operator command: a target Enabled/Disabled state, not the current state.
/// Live Disable = RCON unload then file rename; live Enable = rename then RCON load.
/// Stopped Rust = rename only. No Git, Source, Release or Baseline changes.
/// </summary>
public sealed class SetPluginStateHandler(
    IExclusiveMutationGuard guard,
    IServerStatus serverStatus,
    IPluginRcon rcon,
    IPluginRuntimeFiles runtime,
    IOperationReports reports,
    ILogger<SetPluginStateHandler> logger)
{
    private static readonly string[] Steps = ["checkServer", "unloadPlugin", "renameFile", "loadPlugin"];

    public async Task<SetPluginStateResult> HandleAsync(
        ManagedFile file, bool targetEnabled, CancellationToken cancellationToken)
    {
        // The guard protects the entire read -> RCON -> rename sequence.
        var lease = guard.TryAcquire();
        if (lease is null)
        {
            logger.LogWarning("Plugin state change rejected: mutation in progress. Path={Path}", file.RuntimeRelativePath);
            return new SetPluginStateResult(PluginFileState.Missing, "notSent",
                ErrorCode: "OperationInProgress",
                ErrorMessage: "Another PluginManagement mutation is in progress.");
        }

        await using (lease)
        {
            return await HandleExclusiveAsync(file, targetEnabled, cancellationToken);
        }
    }

    private async Task<SetPluginStateResult> HandleExclusiveAsync(
        ManagedFile file, bool targetEnabled, CancellationToken cancellationToken)
    {
        PluginFileState initial;
        try
        {
            initial = await runtime.GetPluginStateAsync(file, cancellationToken);
        }
        catch (Exception exception) when (IsRuntimeFailure(exception))
        {
            logger.LogError(exception, "Unable to inspect plugin state. Path={Path}", file.RuntimeRelativePath);
            return new SetPluginStateResult(PluginFileState.Missing, "notSent",
                ErrorCode: "RuntimeUnavailable", ErrorMessage: "Runtime files are unavailable or unsafe.");
        }

        var rejection = ValidateRequest(file, initial, targetEnabled);
        if (rejection is not null)
        {
            return rejection;
        }

        var scriptName = Path.GetFileNameWithoutExtension(file.RepositoryRelativePath);
        var report = reports.Begin(
            OperationType.SetPluginState, source: null, Steps, initialPhase: "checkServer");

        bool running;
        try
        {
            running = (await serverStatus.GetAsync(cancellationToken)).IsRunning;
            report.CompleteStep("checkServer");
        }
        catch (Exception exception) when (exception is ServerStatusUnavailableException or HttpRequestException or
            TaskCanceledException)
        {
            logger.LogError(exception, "Plugin change blocked: server status unknown. Path={Path}, OperationId={OperationId}",
                file.RuntimeRelativePath, report.Id);
            return Failed(report, initial, "notSent", "ServerStatusUnavailable",
                "Rust server state could not be determined.", "checkServer");
        }

        logger.LogInformation(
            "Changing plugin state. Path={Path}, InitialState={InitialState}, TargetEnabled={TargetEnabled}, ServerRunning={ServerRunning}, OperationId={OperationId}",
            file.RuntimeRelativePath, initial, targetEnabled, running, report.Id);

        var failure = targetEnabled
            ? await EnableAsync(file, scriptName, running, report, cancellationToken)
            : await DisableAsync(file, scriptName, running, report, cancellationToken);
        if (failure is not null)
        {
            return failure;
        }

        report.Succeed();
        var state = targetEnabled ? PluginFileState.Enabled : PluginFileState.Disabled;
        logger.LogInformation(
            "Plugin state change completed. Path={Path}, State={State}, ServerRunning={ServerRunning}, OperationId={OperationId}",
            file.RuntimeRelativePath, state, running, report.Id);
        return new SetPluginStateResult(
            state, running ? "commandSent" : "skippedServerStopped", report.Id.Value.ToString());
    }

    private SetPluginStateResult? ValidateRequest(ManagedFile file, PluginFileState initial, bool targetEnabled)
    {
        if (initial == PluginFileState.Conflict)
        {
            logger.LogWarning("Plugin state change rejected: conflicting physical files. Path={Path}", file.RuntimeRelativePath);
            return new SetPluginStateResult(initial, "notSent",
                ErrorCode: "PluginFileConflict", ErrorMessage: "Multiple physical variants represent this plugin.");
        }

        if (initial == PluginFileState.Missing)
        {
            logger.LogWarning("Plugin state change rejected: missing plugin. Path={Path}", file.RuntimeRelativePath);
            return new SetPluginStateResult(initial, "notSent",
                ErrorCode: "PluginNotInstalled", ErrorMessage: "The plugin is not installed.");
        }

        if ((initial == PluginFileState.Enabled) == targetEnabled)
        {
            logger.LogDebug("Plugin state already matches requested target. Path={Path}, State={State}",
                file.RuntimeRelativePath, initial);
            return new SetPluginStateResult(initial, "notSent");
        }

        var scriptName = Path.GetFileNameWithoutExtension(file.RepositoryRelativePath);
        if (!Regex.IsMatch(scriptName, @"\A[A-Za-z0-9_-]+\z", RegexOptions.CultureInvariant))
        {
            logger.LogWarning("Plugin name rejected for RCON safety. Path={Path}", file.RuntimeRelativePath);
            return new SetPluginStateResult(initial, "notSent",
                ErrorCode: "InvalidPluginName", ErrorMessage: "The plugin name is not safe for an RCON command.");
        }

        return null;
    }

    private async Task<SetPluginStateResult?> DisableAsync(
        ManagedFile file, string scriptName, bool running,
        OperationReportTracker report, CancellationToken cancellationToken)
    {
        // targetEnabled == false, i.e. the OPERATOR REQUESTED Disable.
        // Unload is required only while the Rust process is actually running.
        if (running && !await SendRconAsync("oxide.unload", scriptName, "unloadPlugin", report, cancellationToken))
        {
            return Failed(report, PluginFileState.Enabled, "failed",
                "RconUnloadFailed", "RCON unload command failed; file was not renamed.", "unloadPlugin");
        }

        if (!running)
        {
            report.CompleteStep("unloadPlugin"); // explicitly skipped: the Rust process is stopped
            logger.LogDebug("Skipping unload for stopped Rust server. Path={Path}", file.RuntimeRelativePath);
        }

        var error = await RenameAsync(file, targetEnabled: false, report, cancellationToken);
        if (error is null)
        {
            report.CompleteStep("loadPlugin"); // no load on the Disable path
            return null;
        }

        // Unload already succeeded but rename did not. Attempt compensation; retain exact file state.
        bool? compensated = running ? await TryCompensateUnloadAsync(file, scriptName, report) : null;
        var actual = await ReadActualStateAsync(file, PluginFileState.Enabled);
        report.CompleteStep("loadPlugin");
        return Failed(report, actual, running ? "commandSent" : "notSent",
            error is PluginFileConflictException ? "PluginFileConflict" : "RuntimeRenameFailed",
            "Runtime rename failed.", "renameFile", compensated);
    }

    private async Task<SetPluginStateResult?> EnableAsync(
        ManagedFile file, string scriptName, bool running,
        OperationReportTracker report, CancellationToken cancellationToken)
    {
        report.CompleteStep("unloadPlugin"); // no unload on the Enable path
        var error = await RenameAsync(file, targetEnabled: true, report, cancellationToken);
        if (error is not null)
        {
            return Failed(report, await ReadActualStateAsync(file, PluginFileState.Disabled), "notSent",
                error is PluginFileConflictException ? "PluginFileConflict" : "RuntimeRenameFailed",
                "Runtime rename failed.", "renameFile");
        }

        if (!running)
        {
            report.CompleteStep("loadPlugin"); // stopped server: no RCON connection needed
            return null;
        }

        if (!await SendRconAsync("oxide.load", scriptName, "loadPlugin", report, cancellationToken))
        {
            // File was enabled; do not lie about physical state or auto-revert it.
            return Failed(report, await ReadActualStateAsync(file, PluginFileState.Enabled), "failed",
                "RconLoadFailed", "File was enabled, but the RCON load command failed.", "loadPlugin");
        }

        return null;
    }

    private async Task<bool> SendRconAsync(
        string command, string scriptName, string step,
        OperationReportTracker report, CancellationToken cancellationToken)
    {
        report.SetPhase(step);
        try
        {
            await rcon.ExecuteAsync(command + " " + scriptName, cancellationToken);
            report.CompleteStep(step);
            logger.LogInformation("RCON command sent. Command={Command}, Plugin={Plugin}, OperationId={OperationId}",
                command, scriptName, report.Id);
            return true;
        }
        catch (Exception exception) when (IsRconFailure(exception))
        {
            logger.LogError(exception,
                "RCON command failed. Command={Command}, Plugin={Plugin}, OperationId={OperationId}",
                command, scriptName, report.Id);
            return false;
        }
    }

    private async Task<Exception?> RenameAsync(
        ManagedFile file, bool targetEnabled,
        OperationReportTracker report, CancellationToken cancellationToken)
    {
        report.SetPhase("renameFile");
        try
        {
            await runtime.SetPluginEnabledAsync(file, targetEnabled, cancellationToken);
            report.CompleteStep("renameFile");
            return null;
        }
        catch (Exception exception) when (IsRuntimeFailure(exception))
        {
            logger.LogError(exception,
                "Plugin rename failed. Path={Path}, TargetEnabled={TargetEnabled}, OperationId={OperationId}",
                file.RuntimeRelativePath, targetEnabled, report.Id);
            return exception;
        }
    }

    private async Task<bool> TryCompensateUnloadAsync(
        ManagedFile file, string scriptName, OperationReportTracker report)
    {
        try
        {
            await rcon.ExecuteAsync("oxide.load " + scriptName, CancellationToken.None);
            report.SetRollback(new RollbackResult(RollbackStatus.Succeeded, "Sent compensating oxide.load."));
            logger.LogWarning("Sent compensating RCON load after rename failure. Path={Path}, OperationId={OperationId}",
                file.RuntimeRelativePath, report.Id);
            return true;
        }
        catch (Exception exception) when (IsRconFailure(exception))
        {
            report.SetRollback(new RollbackResult(RollbackStatus.Failed, "Compensating oxide.load failed."));
            logger.LogError(exception,
                "Compensating RCON load failed. Path={Path}, OperationId={OperationId}",
                file.RuntimeRelativePath, report.Id);
            return false;
        }
    }

    private async Task<PluginFileState> ReadActualStateAsync(ManagedFile file, PluginFileState fallback)
    {
        try
        {
            return await runtime.GetPluginStateAsync(file, CancellationToken.None);
        }
        catch (Exception exception) when (IsRuntimeFailure(exception))
        {
            logger.LogWarning(exception, "Unable to inspect final plugin state. Path={Path}", file.RuntimeRelativePath);
            return fallback;
        }
    }

    private static SetPluginStateResult Failed(
        OperationReportTracker report,
        PluginFileState state,
        string rconStatus,
        string code,
        string message,
        string phase,
        bool? compensated = null)
    {
        report.FailStep(phase);
        report.Fail(new OperationFailure(phase, code, message));
        return new SetPluginStateResult(state, rconStatus,
            report.Id.Value.ToString(), code, message, compensated);
    }

    private static bool IsRuntimeFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or RuntimeFilesException;

    private static bool IsRconFailure(Exception exception) =>
        exception is PluginRconException or HttpRequestException or TaskCanceledException;
}
