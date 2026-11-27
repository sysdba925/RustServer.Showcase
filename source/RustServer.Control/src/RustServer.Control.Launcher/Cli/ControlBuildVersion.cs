using System.Reflection;

namespace RustServer.Control.Launcher.Cli;

public static class ControlBuildVersion
{
    public static string GetDisplayVersion()
    {
        var assembly = typeof(ControlBuildVersion).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";
        return $"RustServer.Control {version}";
    }
}
