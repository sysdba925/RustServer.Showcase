using RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Queries;

public sealed class ResolvePluginsHandler(IPluginCatalogStore store)
{
    public async Task<IReadOnlyDictionary<string, Guid>> HandleAsync(
        IReadOnlyList<string> scriptNames, CancellationToken cancellationToken)
    {
        var candidates = await store.ResolveScriptNamesAsync(scriptNames, cancellationToken);
        var resolved = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in scriptNames)
        {
            if (candidates.TryGetValue(name, out var id)) resolved.TryAdd(name, id);
        }

        return resolved;
    }
}
