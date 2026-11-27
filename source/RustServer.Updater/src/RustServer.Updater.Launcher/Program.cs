using RustServer.Updater.Launcher.Cli;

namespace RustServer.Updater.Launcher;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var result = await UpdaterCommandDispatcher.DispatchAsync(args);

        if (result.ExitCode is int exitCode)
        {
            return exitCode;
        }

        await global::Program.RunWebHostAsync([], result.Configuration);
        return 0;
    }
}
