using System.Reflection;

namespace RustServer.Plugins.Launcher.Cli;

public static class PluginsBuildVersion
{
    public static string GetDisplayVersion()
    {
        var assembly = typeof(PluginsBuildVersion).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";
        return $"RustServer.Plugins {version}";
    }
}
