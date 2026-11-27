namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

public sealed class CatalogRestorePreviewIssue
{
    public CatalogRestorePreviewIssue(
        CatalogRestorePreviewIssueCategory category,
        string path,
        string message)
    {
        Category = category;
        Path = path ?? throw new ArgumentNullException(nameof(path));
        Message = message ?? throw new ArgumentNullException(nameof(message));
    }

    public CatalogRestorePreviewIssueCategory Category { get; }

    public string Path { get; }

    public string Message { get; }

    internal bool IsError => Category != CatalogRestorePreviewIssueCategory.UnmappedField;
}
