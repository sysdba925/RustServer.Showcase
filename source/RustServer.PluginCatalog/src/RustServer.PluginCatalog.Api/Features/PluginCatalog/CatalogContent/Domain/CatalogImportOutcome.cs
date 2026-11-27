namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

// Counts distinguish inserts from filling missing fields; re-importing identical data is a no-op.
public sealed record CatalogImportOutcome(
    int SitesAdded,
    int TagsAdded,
    int FoldersAdded,
    int PluginsAdded,
    int SitesUpdated = 0,
    int PluginsUpdated = 0);
