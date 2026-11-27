namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Ports;

// Only catalog-owned data; the database schema and migration history must survive.
internal interface ICatalogWipeStore
{
    Task ClearAsync(CancellationToken cancellationToken);
}
