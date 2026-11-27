namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

public sealed class CatalogRestorePreviewPlugin
{
    public CatalogRestorePreviewPlugin(
        Guid? pluginId,
        string name,
        IReadOnlyList<CatalogRestorePreviewIssue> issues,
        string? importAction = null)
    {
        PluginId = pluginId;
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Issues = issues ?? throw new ArgumentNullException(nameof(issues));
        ImportAction = importAction;
        Status = ResolveStatus(issues);
    }

    public Guid? PluginId { get; }

    public string Name { get; }

    public CatalogRestorePreviewStatus Status { get; }

    public IReadOnlyList<CatalogRestorePreviewIssue> Issues { get; }

    // Add / Skip, evaluated using exactly the same existence checks as Commit.
    public string? ImportAction { get; }

    private static CatalogRestorePreviewStatus ResolveStatus(IReadOnlyList<CatalogRestorePreviewIssue> issues)
    {
        if (issues.Any(issue => issue.IsError))
        {
            return CatalogRestorePreviewStatus.Error;
        }

        return issues.Count > 0
            ? CatalogRestorePreviewStatus.Warning
            : CatalogRestorePreviewStatus.OK;
    }
}
