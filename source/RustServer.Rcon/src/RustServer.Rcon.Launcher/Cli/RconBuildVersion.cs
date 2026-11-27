using System.Reflection;

namespace RustServer.Rcon.Launcher.Cli;

public static class RconBuildVersion
{
    public static string GetDisplayVersion()
    {
        var assembly = typeof(RconBuildVersion).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";

        return $"RustServer.Rcon {version}";
    }
}
