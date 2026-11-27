using RustServer.PluginCatalog.Api.Features.PluginCatalog.Organization.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Sites.Domain;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Ports;

// Import depends only on provider-neutral existence checks and insertion, never on merge/update.
internal interface ICatalogImportStore
{
    Task<bool> SiteExistsAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<Tag>> ListTagsAsync(CancellationToken cancellationToken);
    Task<bool> FolderExistsAsync(Guid id, CancellationToken cancellationToken);
    Task<bool> PluginExistsAsync(Guid id, string slug, string? scriptName, CancellationToken cancellationToken);

    Task InsertSiteAsync(Site site, CancellationToken cancellationToken);
    Task InsertTagAsync(Tag tag, CancellationToken cancellationToken);
    Task InsertFolderAsync(Folder folder, CancellationToken cancellationToken);

    Task<ICatalogImportUnit> BeginPluginUnitAsync(CancellationToken cancellationToken);
    Task InsertPluginAsync(Plugin plugin, CancellationToken cancellationToken);
}
