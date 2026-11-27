using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;

internal sealed class CatalogContentNormalizationResult
{
    public PreparedCatalog Prepared { get; } = new();

    public List<CatalogContentPluginState> Plugins { get; } = [];

    public List<CatalogContentRecordState> Sources { get; } = [];

    public List<CatalogContentRecordState> Media { get; } = [];

    public List<CatalogContentRecordState> Sites { get; } = [];

    public List<CatalogContentRecordState> Tags { get; } = [];

    public List<CatalogContentRecordState> Folders { get; } = [];

    public List<CatalogContentRecordState> PluginTags { get; } = [];

    public List<CatalogContentRecordState> PluginFolders { get; } = [];

    public List<CatalogRestorePreviewIssue> GlobalIssues { get; } = [];
}
