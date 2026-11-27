using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Ports;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;

internal sealed class RestoreCommitHandler
{
    private readonly RestorePreviewHandler _preview;
    private readonly CatalogImportOrchestrator _orchestrator;

    public RestoreCommitHandler(RestorePreviewHandler preview, CatalogImportOrchestrator orchestrator)
    {
        _preview = preview;
        _orchestrator = orchestrator;
    }

    public async Task<CatalogResult<CatalogImportOutcome>> HandleAsync(
        Stream content, string? contentType, CancellationToken cancellationToken)
    {
        try
        {
            // Structural, relational and media validation are all completed before the first insert.
            var prepared = await _preview.PrepareAsync(
                content, contentType, cancellationToken, retainOriginals: true);
            if (prepared.Preview.Summary.Status == CatalogRestorePreviewStatus.Error)
            {
                var firstIssue = prepared.Preview.Plugins
                    .SelectMany(plugin => plugin.Issues)
                    .Concat(prepared.Preview.GlobalIssues)
                    .FirstOrDefault(issue => issue.IsError);
                var detail = firstIssue is null
                    ? "The import input contains invalid data."
                    : $"{firstIssue.Path}: {firstIssue.Message}";
                return CatalogResult<CatalogImportOutcome>.Fail(new CatalogFailure(
                    CatalogFailureKind.UnprocessableEntity,
                    "catalog_import_validation_failed",
                    "Catalog import failed validation.", detail));
            }

            var outcome = await _orchestrator.ImportAsync(
                prepared.Normalized.Prepared, prepared.Input.ArchiveOriginals, cancellationToken);
            return CatalogResult<CatalogImportOutcome>.Success(outcome);
        }
        catch (CatalogContentInputException exception)
        {
            return CatalogResult<CatalogImportOutcome>.Fail(
                RestorePreviewHandler.CreateFailure(exception));
        }
        catch (RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports.PluginMediaStorageException exception)
        {
            return CatalogResult<CatalogImportOutcome>.Fail(exception.Kind switch
            {
                RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports.PluginMediaStorageFailureKind.UploadTooLarge => CatalogFailures.UploadTooLarge(),
                RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports.PluginMediaStorageFailureKind.UnsupportedMediaType => CatalogFailures.UnsupportedMediaType(),
                _ => CatalogFailures.MediaStorageUnavailable()
            });
        }
    }
}
