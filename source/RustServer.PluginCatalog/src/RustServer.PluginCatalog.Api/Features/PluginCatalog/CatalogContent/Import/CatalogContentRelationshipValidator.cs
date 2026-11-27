using RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;

internal sealed class CatalogContentRelationshipValidator
{
    public void Validate(CatalogContentNormalizationResult normalized)
    {
        ArgumentNullException.ThrowIfNull(normalized);

        AddDuplicatePluginIdentifiers(normalized.Plugins);
        AddDuplicateSlugs(normalized.Plugins);
        AddDuplicateIdentifiers(normalized.Sources);
        AddDuplicateIdentifiers(normalized.Media);
        AddDuplicateIdentifiers(normalized.Sites);
        AddDuplicateIdentifiers(normalized.Tags);
        AddDuplicateIdentifiers(normalized.Folders);
        AddDuplicateAssociations(normalized.PluginTags);
        AddDuplicateAssociations(normalized.PluginFolders);

        var pluginsById = GetUniquePlugins(normalized.Plugins);
        var mediaById = GetUniqueRecords(normalized.Media);
        var sitesById = GetUniqueRecords(normalized.Sites);
        var tagsById = GetUniqueRecords(normalized.Tags);
        var foldersById = GetUniqueRecords(normalized.Folders);

        ValidateSources(normalized.Sources, sitesById, pluginsById, normalized.GlobalIssues);
        ValidatePluginMedia(normalized.Media, pluginsById, normalized.GlobalIssues);
        ValidatePluginIcons(normalized.Plugins, mediaById);
        ValidateAssociations(normalized.PluginTags, tagsById, "tag_id", pluginsById, normalized.GlobalIssues);
        ValidateAssociations(normalized.PluginFolders, foldersById, "folder_id", pluginsById, normalized.GlobalIssues);

        AddIndependentIssues(normalized.Sites, normalized.GlobalIssues);
        AddIndependentIssues(normalized.Tags, normalized.GlobalIssues);
        AddIndependentIssues(normalized.Folders, normalized.GlobalIssues);
    }

    private static void ValidateSources(
        IReadOnlyList<CatalogContentRecordState> sources,
        IReadOnlyDictionary<Guid, CatalogContentRecordState> sitesById,
        IReadOnlyDictionary<Guid, CatalogContentPluginState> pluginsById,
        List<CatalogRestorePreviewIssue> globalIssues)
    {
        foreach (var source in sources)
        {
            if (source.RelatedId.HasValue)
            {
                ValidateReference(source, source.RelatedId, sitesById, "site_id", "site");
            }

            AttachToPlugin(source, pluginsById, globalIssues);
        }
    }

    private static void ValidatePluginMedia(
        IReadOnlyList<CatalogContentRecordState> mediaRecords,
        IReadOnlyDictionary<Guid, CatalogContentPluginState> pluginsById,
        List<CatalogRestorePreviewIssue> globalIssues)
    {
        foreach (var media in mediaRecords)
        {
            AttachToPlugin(media, pluginsById, globalIssues);
        }
    }

    private static void ValidatePluginIcons(
        IReadOnlyList<CatalogContentPluginState> plugins,
        IReadOnlyDictionary<Guid, CatalogContentRecordState> mediaById)
    {
        foreach (var plugin in plugins)
        {
            if (!plugin.IconMediaId.HasValue)
            {
                continue;
            }

            if (!plugin.Id.HasValue
                || !mediaById.TryGetValue(plugin.IconMediaId.Value, out var media)
                || media.PluginId != plugin.Id
                || media.MediaKind != PluginMediaKind.Icon
                || media.Issues.Any(issue => issue.IsError))
            {
                plugin.Issues.Add(new CatalogRestorePreviewIssue(
                    CatalogRestorePreviewIssueCategory.InvalidRelationship,
                    $"{plugin.Path}.icon_media_id",
                    "icon_media_id must reference a valid Icon media record belonging to the same plugin."));
            }
        }
    }

    private static void ValidateAssociations(
        IReadOnlyList<CatalogContentRecordState> associations,
        IReadOnlyDictionary<Guid, CatalogContentRecordState> relatedRecords,
        string relatedField,
        IReadOnlyDictionary<Guid, CatalogContentPluginState> pluginsById,
        List<CatalogRestorePreviewIssue> globalIssues)
    {
        foreach (var association in associations)
        {
            ValidateReference(association, association.RelatedId, relatedRecords, relatedField, relatedField[..^3]);
            AttachToPlugin(association, pluginsById, globalIssues);
        }
    }

    private static void ValidateReference(
        CatalogContentRecordState record,
        Guid? relatedId,
        IReadOnlyDictionary<Guid, CatalogContentRecordState> relatedRecords,
        string field,
        string relationshipName)
    {
        if (!relatedId.HasValue
            || !relatedRecords.TryGetValue(relatedId.Value, out var relatedRecord)
            || relatedRecord.Issues.Any(issue => issue.IsError))
        {
            record.Issues.Add(new CatalogRestorePreviewIssue(
                CatalogRestorePreviewIssueCategory.InvalidRelationship,
                $"{record.Path}.{field}",
                $"{field} must reference one valid {relationshipName} record."));
        }
    }

    private static void AttachToPlugin(
        CatalogContentRecordState record,
        IReadOnlyDictionary<Guid, CatalogContentPluginState> pluginsById,
        List<CatalogRestorePreviewIssue> globalIssues)
    {
        if (!record.PluginId.HasValue || !pluginsById.TryGetValue(record.PluginId.Value, out var plugin))
        {
            record.Issues.Add(new CatalogRestorePreviewIssue(
                CatalogRestorePreviewIssueCategory.InvalidRelationship,
                $"{record.Path}.plugin_id",
                "plugin_id must reference one valid plugin record."));
            globalIssues.AddRange(record.Issues);
            return;
        }

        plugin.Issues.AddRange(record.Issues);
    }

    private static void AddDuplicatePluginIdentifiers(IReadOnlyList<CatalogContentPluginState> plugins)
    {
        foreach (var duplicateId in plugins.Where(plugin => plugin.Id.HasValue)
                     .GroupBy(plugin => plugin.Id!.Value)
                     .Where(group => group.Count() > 1))
        {
            foreach (var plugin in duplicateId)
            {
                plugin.Issues.Add(new CatalogRestorePreviewIssue(
                    CatalogRestorePreviewIssueCategory.DuplicateIdentifier,
                    $"{plugin.Path}.id",
                    "Another plugin record uses the same id."));
            }
        }
    }

    private static void AddDuplicateSlugs(IReadOnlyList<CatalogContentPluginState> plugins)
    {
        foreach (var duplicateSlug in plugins.Where(plugin => plugin.Slug is not null)
                     .GroupBy(plugin => plugin.Slug!, StringComparer.Ordinal)
                     .Where(group => group.Count() > 1))
        {
            foreach (var plugin in duplicateSlug)
            {
                plugin.Issues.Add(new CatalogRestorePreviewIssue(
                    CatalogRestorePreviewIssueCategory.InvalidField,
                    $"{plugin.Path}.slug",
                    "Another plugin record uses the same slug."));
            }
        }
    }

    private static void AddDuplicateIdentifiers(IReadOnlyList<CatalogContentRecordState> records)
    {
        foreach (var duplicateId in records.Where(record => record.Id.HasValue)
                     .GroupBy(record => record.Id!.Value)
                     .Where(group => group.Count() > 1))
        {
            foreach (var record in duplicateId)
            {
                record.Issues.Add(new CatalogRestorePreviewIssue(
                    CatalogRestorePreviewIssueCategory.DuplicateIdentifier,
                    $"{record.Path}.id",
                    "Another record in this collection uses the same id."));
            }
        }
    }

    private static void AddDuplicateAssociations(IReadOnlyList<CatalogContentRecordState> associations)
    {
        foreach (var duplicate in associations
                     .Where(association => association.PluginId.HasValue && association.RelatedId.HasValue)
                     .GroupBy(association => (association.PluginId!.Value, association.RelatedId!.Value))
                     .Where(group => group.Count() > 1))
        {
            foreach (var association in duplicate)
            {
                association.Issues.Add(new CatalogRestorePreviewIssue(
                    CatalogRestorePreviewIssueCategory.DuplicateIdentifier,
                    association.Path,
                    "The association is duplicated."));
            }
        }
    }

    private static Dictionary<Guid, CatalogContentPluginState> GetUniquePlugins(
        IReadOnlyList<CatalogContentPluginState> plugins)
    {
        return plugins.Where(plugin => plugin.Id.HasValue)
            .GroupBy(plugin => plugin.Id!.Value)
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single());
    }

    private static Dictionary<Guid, CatalogContentRecordState> GetUniqueRecords(
        IReadOnlyList<CatalogContentRecordState> records)
    {
        return records.Where(record => record.Id.HasValue)
            .GroupBy(record => record.Id!.Value)
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single());
    }

    private static void AddIndependentIssues(
        IReadOnlyList<CatalogContentRecordState> records,
        List<CatalogRestorePreviewIssue> globalIssues)
    {
        foreach (var record in records)
        {
            globalIssues.AddRange(record.Issues);
        }
    }
}
