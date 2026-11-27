namespace RustServer.Control.Launcher.Cli;

public sealed record ControlCommandResult(int? ExitCode, IReadOnlyDictionary<string, string?>? Configuration = null);
