using RustServer.Rcon.Launcher.Cli;

namespace RustServer.Rcon.Launcher;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var command = await RconCommandDispatcher.DispatchAsync(args);

        if (command.ExitCode is int exitCode)
        {
            return exitCode;
        }

        await global::Program.RunWebHostAsync([], command.Configuration);
        return 0;
    }
}
