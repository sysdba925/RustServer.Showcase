using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;

internal sealed class CatalogContentPluginState
{
    public CatalogContentPluginState(
        Guid? id,
        string name,
        string? slug,
        Guid? iconMediaId,
        DateOnly? lastCheckedDate,
        DateTimeOffset? createdAt,
        DateTimeOffset? updatedAt,
        string path,
        List<CatalogRestorePreviewIssue> issues)
    {
        Id = id;
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Slug = slug;
        IconMediaId = iconMediaId;
        LastCheckedDate = lastCheckedDate;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
        Path = path ?? throw new ArgumentNullException(nameof(path));
        Issues = issues ?? throw new ArgumentNullException(nameof(issues));
    }

    public Guid? Id { get; }

    public string Name { get; }

    public string? Slug { get; }

    public Guid? IconMediaId { get; }

    public DateOnly? LastCheckedDate { get; }

    public DateTimeOffset? CreatedAt { get; }

    public DateTimeOffset? UpdatedAt { get; }

    public string Path { get; }

    public List<CatalogRestorePreviewIssue> Issues { get; }
}
