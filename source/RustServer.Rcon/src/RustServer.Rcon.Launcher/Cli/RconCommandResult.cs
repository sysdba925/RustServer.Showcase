namespace RustServer.Rcon.Launcher.Cli;

public sealed record RconCommandResult(
    int? ExitCode,
    IReadOnlyDictionary<string, string?>? Configuration = null);
