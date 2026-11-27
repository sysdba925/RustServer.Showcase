using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;

internal enum CatalogImportChange
{
    Unchanged,
    Added,
    Updated
}

internal sealed class CatalogImportProgress
{
    public int SitesAdded { get; set; }
    public int SitesUpdated { get; set; }
    public int TagsAdded { get; set; }
    public int FoldersAdded { get; set; }
    public int PluginsAdded { get; set; }
    public int PluginsUpdated { get; set; }

    public CatalogImportOutcome ToOutcome() =>
        new(SitesAdded, TagsAdded, FoldersAdded, PluginsAdded, SitesUpdated, PluginsUpdated);
}
