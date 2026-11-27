using System.Reflection;

namespace RustServer.PluginCatalog.Launcher.Cli;

public static class PluginCatalogBuildVersion
{
    public static string GetDisplayVersion()
    {
        var assembly = typeof(PluginCatalogBuildVersion).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";
        return $"RustServer.PluginCatalog {version}";
    }
}
