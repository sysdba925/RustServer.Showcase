using RustServer.PluginCatalog.Api.Features.PluginCatalog.Organization.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Sites.Domain;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;

// Complete typed catalog values prepared by the same validation pass as Preview.
// Never persist these collections until the full relationship/media validation succeeds.
internal sealed class PreparedCatalog
{
    public List<Plugin> Plugins { get; } = [];

    public List<PluginSource> Sources { get; } = [];

    public List<PluginMedia> Media { get; } = [];

    public List<Site> Sites { get; } = [];

    public List<Tag> Tags { get; } = [];

    public List<Folder> Folders { get; } = [];

    public List<(Guid PluginId, Guid TagId)> PluginTags { get; } = [];

    public List<(Guid PluginId, Guid FolderId)> PluginFolders { get; } = [];

    public void ConnectRelationships(IReadOnlyList<CatalogContentPluginState> pluginStates)
    {
        var pluginsById = Plugins.ToDictionary(plugin => plugin.Id);
        var mediaById = Media.ToDictionary(media => media.Id);
        var tagsById = Tags.ToDictionary(tag => tag.Id);
        var foldersById = Folders.ToDictionary(folder => folder.Id);

        foreach (var source in Sources)
        {
            pluginsById[source.PluginId].AddSource(source);
        }

        foreach (var media in Media)
        {
            pluginsById[media.PluginId].AddMedia(media);
        }

        foreach (var state in pluginStates.Where(state => state.IconMediaId.HasValue))
        {
            pluginsById[state.Id!.Value].SetIcon(mediaById[state.IconMediaId!.Value]);
        }

        foreach (var (pluginId, tagId) in PluginTags)
        {
            pluginsById[pluginId].Tags.Add(tagsById[tagId]);
        }

        foreach (var (pluginId, folderId) in PluginFolders)
        {
            pluginsById[pluginId].Folders.Add(foldersById[folderId]);
        }
    }
}
