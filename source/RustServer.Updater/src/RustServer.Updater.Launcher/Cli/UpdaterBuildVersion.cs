using System.Reflection;

namespace RustServer.Updater.Launcher.Cli;

public static class UpdaterBuildVersion
{
    public static string GetVersion()
    {
        var assembly = typeof(UpdaterBuildVersion).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";

        return $"RustServer.Updater {version}";
    }
}
