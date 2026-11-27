using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;

internal sealed record CatalogContentImportPreparation(
    CatalogContentPreviewInput Input,
    CatalogContentNormalizationResult Normalized,
    CatalogRestorePreview Preview);
