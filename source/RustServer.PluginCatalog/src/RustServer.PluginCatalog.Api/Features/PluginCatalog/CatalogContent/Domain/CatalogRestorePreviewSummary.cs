namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

public sealed class CatalogRestorePreviewSummary
{
    public CatalogRestorePreviewSummary(
        CatalogRestorePreviewStatus status,
        int totalPlugins,
        int okPlugins,
        int warningPlugins,
        int errorPlugins,
        int globalIssueCount)
    {
        Status = status;
        TotalPlugins = totalPlugins;
        OkPlugins = okPlugins;
        WarningPlugins = warningPlugins;
        ErrorPlugins = errorPlugins;
        GlobalIssueCount = globalIssueCount;
    }

    public CatalogRestorePreviewStatus Status { get; }

    public int TotalPlugins { get; }

    public int OkPlugins { get; }

    public int WarningPlugins { get; }

    public int ErrorPlugins { get; }

    public int GlobalIssueCount { get; }
}
