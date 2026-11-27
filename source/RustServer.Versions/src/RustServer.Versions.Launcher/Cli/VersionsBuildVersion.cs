using System.Reflection;

namespace RustServer.Versions.Launcher.Cli;

public static class VersionsBuildVersion
{
    public static string GetDisplayVersion()
    {
        var assembly = typeof(VersionsBuildVersion).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";
        return $"RustServer.Versions {version}";
    }
}
