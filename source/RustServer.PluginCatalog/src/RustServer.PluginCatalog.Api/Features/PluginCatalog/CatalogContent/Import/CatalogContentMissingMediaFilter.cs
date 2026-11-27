using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;
using System.Text.Json;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;

// Local media without original bytes must not create a database record or a broken icon FK.
// External media are URL-only and are not filtered.
internal sealed class CatalogContentMissingMediaFilter
{
    public void Apply(CatalogContentPreviewInput input)
    {
        var skippedMediaIds = new HashSet<Guid>();

        input.Document.PluginMedia.RemoveAll(media =>
        {
            if (media?.Fields is null
                || !media.Fields.TryGetValue("storage_key", out var keyValue)
                || keyValue.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var key = keyValue.GetString();
            if (string.IsNullOrWhiteSpace(key) || input.ArchiveMediaStorageKeys.Contains(key))
            {
                // Keep malformed records for validation; present ZIP files need content validation.
                return false;
            }

            if (media.Fields.TryGetValue("id", out var idValue)
                && idValue.ValueKind == JsonValueKind.String
                && Guid.TryParse(idValue.GetString(), out var mediaId))
            {
                skippedMediaIds.Add(mediaId);
            }

            return true;
        });

        if (skippedMediaIds.Count == 0) return;

        foreach (var plugin in input.Document.Plugins)
        {
            if (plugin?.Fields is null
                || !plugin.Fields.TryGetValue("icon_media_id", out var iconValue)
                || iconValue.ValueKind != JsonValueKind.String
                || !Guid.TryParse(iconValue.GetString(), out var iconId)
                || !skippedMediaIds.Contains(iconId))
            {
                continue;
            }

            plugin.Fields.Remove("icon_media_id");
        }
    }
}
