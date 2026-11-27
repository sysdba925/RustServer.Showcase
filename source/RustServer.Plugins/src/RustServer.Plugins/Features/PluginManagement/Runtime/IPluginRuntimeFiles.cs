namespace RustServer.Plugins.Features.PluginManagement.Runtime;

/// <summary>
/// Plugin placement is derived from the filesystem. Git-facing paths are always logical .cs paths.
/// Also supplies placement-aware snapshot restoration for Apply/Revert rollback.
/// </summary>
public interface IPluginRuntimeFiles
{
    Task<IReadOnlyList<RuntimePluginFile>> ListPluginsAsync(CancellationToken cancellationToken);
    Task<string?> GetInstalledVersionAsync(RuntimePluginFile plugin, CancellationToken cancellationToken);
    Task<PluginFileState> GetPluginStateAsync(ManagedFile file, CancellationToken cancellationToken);
    Task<PluginFileState> SetPluginEnabledAsync(ManagedFile file, bool enabled, CancellationToken cancellationToken);
    Task<RuntimeFilePlacement> GetPlacementAsync(ManagedFile file, CancellationToken cancellationToken);
    Task RestoreAsync(ManagedFile file, ReadOnlyMemory<byte> bytes, RuntimeFilePlacement placement, CancellationToken cancellationToken);
}
