using RustServer.PluginCatalog.Launcher.Cli;

namespace RustServer.PluginCatalog.Launcher;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var result = await PluginCatalogCommandDispatcher.DispatchAsync(args);
        if (result.ExitCode is int exitCode)
            return exitCode;

        await global::Program.RunWebHostAsync([], result.Configuration);
        return 0;
    }
}
