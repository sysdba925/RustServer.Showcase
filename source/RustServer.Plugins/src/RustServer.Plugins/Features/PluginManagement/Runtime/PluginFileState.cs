namespace RustServer.Plugins.Features.PluginManagement.Runtime;

public enum PluginFileState
{
    Enabled,
    Disabled,
    Missing,
    Conflict
}

public enum RuntimeFilePlacement
{
    Normal,
    Enabled,
    Disabled
}

public sealed record RuntimePluginFile(ManagedFile File, PluginFileState State);

public sealed class PluginFileConflictException(string logicalPath)
    : IOException($"Multiple physical files resolve to the same plugin: {logicalPath}")
{
    public string LogicalPath { get; } = logicalPath;
}
