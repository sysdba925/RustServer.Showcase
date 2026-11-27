namespace RustServer.Plugins.Launcher.Cli;

public sealed record PluginsCommandResult(
    int? ExitCode, IReadOnlyDictionary<string, string?>? Configuration = null);
