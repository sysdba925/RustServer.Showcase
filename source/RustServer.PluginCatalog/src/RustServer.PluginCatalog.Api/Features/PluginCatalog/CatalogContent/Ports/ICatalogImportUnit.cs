namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Ports;

// Dispose without CommitAsync rolls back when the underlying provider supports transactions.
internal interface ICatalogImportUnit : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}
