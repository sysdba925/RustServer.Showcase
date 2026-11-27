namespace RustServer.Snapshots.Launcher.Cli;

public sealed record SnapshotsCommandResult(
    int? ExitCode,
    IReadOnlyDictionary<string, string?>? Configuration = null);
