using RustServer.Versions.Launcher.Cli;

namespace RustServer.Versions.Launcher;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var cli = await VersionsCommandDispatcher.DispatchAsync(args);
        if (cli.ExitCode is int exitCode)
        {
            return exitCode;
        }

        await global::Program.RunWebHostAsync(cli.Configuration is null ? args : [], cli.Configuration);
        return 0;
    }
}
