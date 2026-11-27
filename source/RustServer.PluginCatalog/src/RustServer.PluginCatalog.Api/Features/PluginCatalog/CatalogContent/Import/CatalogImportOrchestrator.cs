using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Ports;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Organization.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Sites.Domain;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;

// Preview and Commit follow the same insert-or-skip rules. Only Commit writes.
internal sealed class CatalogImportOrchestrator
{
    private readonly ICatalogImportStore _store;
    private readonly IPluginMediaStorage _mediaStorage;
    private readonly ILogger<CatalogImportOrchestrator> _logger;

    public CatalogImportOrchestrator(
        ICatalogImportStore store,
        IPluginMediaStorage mediaStorage,
        ILogger<CatalogImportOrchestrator> logger)
    {
        _store = store;
        _mediaStorage = mediaStorage;
        _logger = logger;
    }

    public Task<CatalogImportCheck> PreviewAsync(
        PreparedCatalog catalog, CancellationToken cancellationToken) =>
        ProcessAsync(catalog, null, persist: false, cancellationToken);

    public async Task<CatalogImportOutcome> ImportAsync(
        PreparedCatalog catalog,
        IReadOnlyDictionary<string, byte[]> archiveOriginals,
        CancellationToken cancellationToken)
    {
        var check = await ProcessAsync(catalog, archiveOriginals, persist: true, cancellationToken);
        return check.Outcome;
    }

    private async Task<CatalogImportCheck> ProcessAsync(
        PreparedCatalog catalog, IReadOnlyDictionary<string, byte[]>? originals,
        bool persist, CancellationToken cancellationToken)
    {
        var progress = new CatalogImportProgress();
        var pluginsToAdd = new HashSet<Guid>();

        await ProcessSitesAsync(catalog.Sites, progress, persist, cancellationToken);
        var resolvedTags = await ProcessTagsAsync(catalog.Tags, progress, persist, cancellationToken);
        ResolvePluginTags(catalog.Plugins, resolvedTags);
        await ProcessFoldersAsync(catalog.Folders, progress, persist, cancellationToken);
        await ProcessPluginsAsync(catalog.Plugins, originals, progress, pluginsToAdd, persist, cancellationToken);

        return new CatalogImportCheck(progress.ToOutcome(), pluginsToAdd);
    }

    private async Task ProcessSitesAsync(
        IEnumerable<Site> sites, CatalogImportProgress progress,
        bool persist, CancellationToken cancellationToken)
    {
        foreach (var site in sites)
        {
            if (await _store.SiteExistsAsync(site.Id, cancellationToken)) continue;
            if (persist) await _store.InsertSiteAsync(site, cancellationToken);
            progress.SitesAdded++;
        }
    }

    private async Task<IReadOnlyDictionary<Guid, Tag>> ProcessTagsAsync(
        IEnumerable<Tag> tags, CatalogImportProgress progress,
        bool persist, CancellationToken cancellationToken)
    {
        // Source UUIDs need not equal the destination UUID. Resolve by stored
        // identity first, then by the name shared across imports.
        var storedTags = await _store.ListTagsAsync(cancellationToken);
        var byId = storedTags.ToDictionary(tag => tag.Id);
        var byName = new Dictionary<string, Tag>(StringComparer.OrdinalIgnoreCase);
        foreach (var stored in storedTags)
        {
            // Existing duplicates are not deleted by importing. Lowest UUID
            // wins for name lookups because ListTagsAsync sorts by UUID.
            byName.TryAdd(stored.Name.Trim(), stored);
        }

        var resolution = new Dictionary<Guid, Tag>();
        foreach (var incoming in tags)
        {
            if (!byId.TryGetValue(incoming.Id, out var target)
                && !byName.TryGetValue(incoming.Name.Trim(), out target))
            {
                target = incoming;
                if (persist) await _store.InsertTagAsync(incoming, cancellationToken);
                progress.TagsAdded++;
            }

            byId.TryAdd(incoming.Id, target!);
            byName.TryAdd(target!.Name.Trim(), target);
            resolution.Add(incoming.Id, target);
        }

        return resolution;
    }

    private static void ResolvePluginTags(
        IEnumerable<Plugin> plugins, IReadOnlyDictionary<Guid, Tag> resolvedTags)
    {
        foreach (var plugin in plugins)
        {
            // Several archive UUIDs can resolve to one stored tag.
            var tags = plugin.Tags.Select(tag => resolvedTags[tag.Id])
                .DistinctBy(tag => tag.Id).ToArray();
            plugin.Tags.Clear();
            foreach (var tag in tags)
            {
                plugin.Tags.Add(tag);
            }
        }
    }

    private async Task ProcessFoldersAsync(
        IEnumerable<Folder> folders, CatalogImportProgress progress,
        bool persist, CancellationToken cancellationToken)
    {
        foreach (var folder in folders)
        {
            if (await _store.FolderExistsAsync(folder.Id, cancellationToken)) continue;
            if (persist) await _store.InsertFolderAsync(folder, cancellationToken);
            progress.FoldersAdded++;
        }
    }

    private async Task ProcessPluginsAsync(
        IEnumerable<Plugin> plugins, IReadOnlyDictionary<string, byte[]>? originals,
        CatalogImportProgress progress, ISet<Guid> pluginsToAdd,
        bool persist, CancellationToken cancellationToken)
    {
        foreach (var plugin in plugins)
        {
            var shouldAdd = persist
                ? await ImportPluginAsync(plugin, originals!, cancellationToken)
                : !await _store.PluginExistsAsync(plugin.Id, plugin.Slug, plugin.ScriptName, cancellationToken);

            if (!shouldAdd) continue;
            pluginsToAdd.Add(plugin.Id);
            progress.PluginsAdded++;
        }
    }

    private async Task<bool> ImportPluginAsync(
        Plugin incoming,
        IReadOnlyDictionary<string, byte[]> archiveOriginals,
        CancellationToken cancellationToken)
    {
        var newMediaKeys = new List<string>();
        try
        {
            await using var unit = await _store.BeginPluginUnitAsync(cancellationToken);
            if (await _store.PluginExistsAsync(incoming.Id, incoming.Slug, incoming.ScriptName, cancellationToken))
            {
                return false;
            }

            await RestoreMediaAsync(incoming, archiveOriginals, newMediaKeys, cancellationToken);
            await _store.InsertPluginAsync(incoming, cancellationToken);
            await unit.CommitAsync(cancellationToken);
            return true;
        }
        catch
        {
            await CleanupMediaAsync(newMediaKeys);
            throw;
        }
    }

    private async Task RestoreMediaAsync(
        Plugin plugin, IReadOnlyDictionary<string, byte[]> originals,
        ICollection<string> newMediaKeys, CancellationToken cancellationToken)
    {
        foreach (var media in plugin.Media.Where(item => item.StorageKey is not null))
        {
            var key = media.StorageKey!;
            if (!originals.TryGetValue(key, out var bytes))
            {
                throw new InvalidOperationException("A catalog media original is unavailable.");
            }

            using var content = new MemoryStream(bytes, writable: false);
            var saved = await _mediaStorage.SaveAsync(
                new PluginMediaStorageWriteRequest(plugin.Id, media.Id, content), cancellationToken);
            newMediaKeys.Add(saved.StorageKey);

            if (saved.StorageKey != key
                || (media.ContentType is not null
                    && !string.Equals(saved.ContentType, media.ContentType, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("The media storage returned an unexpected identity.");
            }
        }
    }

    private async Task CleanupMediaAsync(IEnumerable<string> keys)
    {
        foreach (var key in keys)
        {
            try
            {
                await _mediaStorage.DeleteAsync(key, CancellationToken.None);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Could not clean up media from a failed catalog import.");
            }
        }
    }
}

// The counts and plugin IDs are only a read-only projection of the existing insert checks.
internal sealed record CatalogImportCheck(CatalogImportOutcome Outcome, IReadOnlySet<Guid> PluginsToAdd);
