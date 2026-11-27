namespace RustServer.PluginCatalog.Launcher.Cli;

public sealed record PluginCatalogCommandResult(
    int? ExitCode,
    IReadOnlyDictionary<string, string?>? Configuration = null);
