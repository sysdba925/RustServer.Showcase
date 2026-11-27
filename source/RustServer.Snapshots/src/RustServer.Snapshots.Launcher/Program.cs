using RustServer.Snapshots.Launcher.Cli;

namespace RustServer.Snapshots.Launcher;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var command = await SnapshotsCommandDispatcher.DispatchAsync(args);

        if (command.ExitCode is int exitCode)
        {
            return exitCode;
        }

        await global::Program.RunWebHostAsync([], command.Configuration);
        return 0;
    }
}
