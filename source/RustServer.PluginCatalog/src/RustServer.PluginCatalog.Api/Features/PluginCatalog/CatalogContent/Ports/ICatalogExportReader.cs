using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Ports;

public interface ICatalogExportReader
{
    Task<CatalogContentDocument> ReadSnapshotAsync(CancellationToken cancellationToken);
}
