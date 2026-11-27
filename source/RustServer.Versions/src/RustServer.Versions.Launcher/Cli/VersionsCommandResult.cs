namespace RustServer.Versions.Launcher.Cli;

public sealed record VersionsCommandResult(int? ExitCode, IReadOnlyDictionary<string, string?>? Configuration = null);
