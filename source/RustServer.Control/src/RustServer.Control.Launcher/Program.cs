using RustServer.Control.Launcher.Cli;

namespace RustServer.Control.Launcher;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var cli = await ControlCommandDispatcher.DispatchAsync(args);
        if (cli.ExitCode is int exitCode)
        {
            return exitCode;
        }

        var args1 = new string[0];
        if (cli.Configuration is null)
        {
            args1 = args;
        }

        await global::Program.RunWebHostAsync(args1, cli.Configuration);
        return 0;
    }
}
