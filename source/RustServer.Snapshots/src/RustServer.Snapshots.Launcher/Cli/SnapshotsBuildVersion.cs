using System.Reflection;

namespace RustServer.Snapshots.Launcher.Cli;

public static class SnapshotsBuildVersion
{
    public static string GetDisplayVersion()
    {
        var assembly = typeof(SnapshotsBuildVersion).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";

        return $"RustServer.Snapshots {version}";
    }
}
