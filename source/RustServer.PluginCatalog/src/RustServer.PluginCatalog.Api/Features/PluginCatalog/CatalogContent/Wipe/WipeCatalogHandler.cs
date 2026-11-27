using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Ports;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Wipe;

internal sealed class WipeCatalogHandler(
    ICatalogWipeStore store,
    ICatalogWipeMediaStorage mediaStorage,
    ILogger<WipeCatalogHandler> logger)
{
    private readonly ICatalogWipeStore _store = store;
    private readonly ICatalogWipeMediaStorage _mediaStorage = mediaStorage;
    private readonly ILogger<WipeCatalogHandler> _logger = logger;

    public async Task<CatalogResult<bool>> HandleAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _mediaStorage.ValidateAsync(cancellationToken);
            await _store.ClearAsync(cancellationToken);

            // Keep the database empty even if filesystem cleanup fails; rerunning Wipe
            // removes orphaned files without creating dangling database references.
            await _mediaStorage.ClearAsync(cancellationToken);
            return CatalogResult<bool>.Success(true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Catalog Wipe did not fully complete; retry may be needed.");
            return CatalogResult<bool>.Fail(new CatalogFailure(
                CatalogFailureKind.Unavailable,
                "catalog_wipe_failed",
                "Catalog wipe did not complete.",
                "The catalog could not be fully cleared. Check service logs and retry after resolving the failure."));
        }
    }
}
