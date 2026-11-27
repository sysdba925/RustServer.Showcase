namespace RustServer.Updater.Launcher.Cli;

public sealed record UpdaterCommandResult(
    int? ExitCode,
    IReadOnlyDictionary<string, string?>? Configuration = null);
