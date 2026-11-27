using RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;

internal sealed class CatalogContentRecordState
{
    public CatalogContentRecordState(
        Guid? id,
        Guid? pluginId,
        Guid? relatedId,
        string? storageKey,
        PluginMediaKind? mediaKind,
        string path,
        List<CatalogRestorePreviewIssue> issues,
        int? sortOrder = null,
        string? contentType = null)
    {
        Id = id;
        PluginId = pluginId;
        RelatedId = relatedId;
        StorageKey = storageKey;
        MediaKind = mediaKind;
        Path = path ?? throw new ArgumentNullException(nameof(path));
        Issues = issues ?? throw new ArgumentNullException(nameof(issues));
        SortOrder = sortOrder;
        ContentType = contentType;
    }

    public Guid? Id { get; }

    public Guid? PluginId { get; }

    public Guid? RelatedId { get; }

    public string? StorageKey { get; }

    public PluginMediaKind? MediaKind { get; }

    public string Path { get; }

    public List<CatalogRestorePreviewIssue> Issues { get; }

    public int? SortOrder { get; }

    public string? ContentType { get; }
}
