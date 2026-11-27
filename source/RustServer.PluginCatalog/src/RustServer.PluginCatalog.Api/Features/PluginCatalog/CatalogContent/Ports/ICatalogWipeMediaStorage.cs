namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Ports;

internal interface ICatalogWipeMediaStorage
{
    // Refuse unsafe storage roots or symlinks before any database changes.
    Task ValidateAsync(CancellationToken cancellationToken);

    // Empty the two Catalog-owned storage trees without deleting their roots.
    Task ClearAsync(CancellationToken cancellationToken);
}
