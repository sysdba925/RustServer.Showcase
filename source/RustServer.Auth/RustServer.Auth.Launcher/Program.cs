using RustServer.Auth.Launcher.Cli;

namespace RustServer.Auth.Launcher;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        AuthCommandResult result = await AuthCommandDispatcher.DispatchAsync(args);

        if (result.ExitCode.HasValue)
        {
            return result.ExitCode.Value;
        }

        await global::Program.RunWebHostAsync(
            args: [],
            configuration: result.Configuration);

        return 0;
    }
}
