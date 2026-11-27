using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

public interface IBulkVersionLookup
{
    Task<IReadOnlyDictionary<Guid, PluginVersionInfo>> LookupAsync(
        string siteKey,
        IReadOnlyList<BulkVersionRequest> plugins,
        CancellationToken cancellationToken);
}
