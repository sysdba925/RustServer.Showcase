namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

public sealed class CatalogRestorePreview
{
    public CatalogRestorePreview(
        CatalogRestorePreviewSummary summary,
        IReadOnlyList<CatalogRestorePreviewPlugin> plugins,
        IReadOnlyList<CatalogRestorePreviewIssue> globalIssues,
        CatalogImportOutcome? plannedChanges = null)
    {
        Summary = summary ?? throw new ArgumentNullException(nameof(summary));
        Plugins = plugins ?? throw new ArgumentNullException(nameof(plugins));
        GlobalIssues = globalIssues ?? throw new ArgumentNullException(nameof(globalIssues));
        PlannedChanges = plannedChanges;
    }

    public CatalogRestorePreviewSummary Summary { get; }

    public IReadOnlyList<CatalogRestorePreviewPlugin> Plugins { get; }

    public IReadOnlyList<CatalogRestorePreviewIssue> GlobalIssues { get; }

    // A snapshot of what Commit would add at preview time (null if input is invalid).
    public CatalogImportOutcome? PlannedChanges { get; }
}
