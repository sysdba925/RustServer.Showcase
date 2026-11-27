using RustServer.Plugins.Launcher.Cli;

namespace RustServer.Plugins.Launcher;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var cli = await PluginsCommandDispatcher.DispatchAsync(args);

        if (cli.ExitCode is int code)
        {
            return code;
        }

        await global::Program.RunWebHostAsync(
            cli.Configuration is null ? args : [],
            cli.Configuration);

        return 0;
    }
}
