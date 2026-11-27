using RustServer.PluginCatalog.Api.Features.PluginCatalog.Organization.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Sites.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;

internal sealed class CatalogContentNormalizer
{
    private const string DefaultTagColor = "#808080";

    private static readonly HashSet<string> PluginFields = new(StringComparer.Ordinal)
    {
        "id", "name", "slug", "script_name", "description", "author", "notes", "source_description", "price", "currency",
        "current_known_version", "last_published_date", "last_checked_date", "icon_media_id", "created_at", "updated_at"
    };

    private static readonly HashSet<string> SourceFields = new(StringComparer.Ordinal)
    {
        "id", "plugin_id", "site_id", "url", "label"
    };

    private static readonly HashSet<string> MediaFields = new(StringComparer.Ordinal)
    {
        "id", "plugin_id", "kind", "caption", "sort_order", "storage_key", "external_url", "content_type"
    };

    private static readonly HashSet<string> SiteFields = new(StringComparer.Ordinal)
    {
        "id", "name", "base_url"
    };

    private static readonly HashSet<string> TagFields = new(StringComparer.Ordinal)
    {
        "id", "name", "color"
    };

    private static readonly HashSet<string> FolderFields = new(StringComparer.Ordinal)
    {
        "id", "name"
    };

    private static readonly HashSet<string> PluginTagFields = new(StringComparer.Ordinal)
    {
        "plugin_id", "tag_id"
    };

    private static readonly HashSet<string> PluginFolderFields = new(StringComparer.Ordinal)
    {
        "plugin_id", "folder_id"
    };

    public CatalogContentNormalizationResult Normalize(CatalogContentPreviewInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var document = input.Document;
        var result = new CatalogContentNormalizationResult();

        ReportDocumentFields(document, result);
        NormalizePlugins(document.Plugins, input.IsZip, document, result);
        NormalizeSources(document.PluginSources, input.IsZip, document, result);
        NormalizeMedia(document.PluginMedia, input.IsZip, document, result);
        NormalizeSites(document.Sites, input.IsZip, document, result);
        NormalizeTags(document.Tags, input.IsZip, document, result);
        NormalizeFolders(document.Folders, input.IsZip, document, result);
        NormalizePluginTags(document.PluginTags, document, result);
        NormalizePluginFolders(document.PluginFolders, document, result);

        return result;
    }

    private static void ReportDocumentFields(CatalogContentDocument document, CatalogContentNormalizationResult result)
    {
        foreach (var field in document.AdditionalFields.Keys.OrderBy(name => name, StringComparer.Ordinal))
        {
            AddUnmappedField(result.GlobalIssues, field);
        }
    }

    private static void NormalizePlugins(
        IReadOnlyList<CatalogContentRecord> records,
        bool isZip,
        CatalogContentDocument document,
        CatalogContentNormalizationResult result)
    {
        for (var index = 0; index < records.Count; index++)
        {
            var path = $"plugins[{index}]";
            var issues = new List<CatalogRestorePreviewIssue>();
            var record = RequireRecord(records[index], path, document, issues);
            ReportUnknownFields(record, PluginFields, path, document, issues);

            var id = ReadEntityIdentifier(record, "id", path, isZip, document, issues);
            var name = ReadRequiredText(record, "name", path, Plugin.NameMaxLength, document, issues);
            var slugIsAbsent = IsFieldAbsentOrNull(record, "slug");
            var slug = ReadOptionalText(record, "slug", path, Plugin.SlugMaxLength, document, issues);
            if (slugIsAbsent)
            {
                slug = CreateSlug(name);
            }
            else if (slug is null)
            {
                AddInvalidField(issues, $"{path}.slug", "slug must contain 1 to 160 characters.");
            }
            else if (slug is not null)
            {
                slug = slug.ToLowerInvariant();
            }

            var scriptName = ReadOptionalScriptName(record, path, issues);
            var description = ReadOptionalText(record, "description", path, Plugin.DescriptionMaxLength, document, issues);
            var author = ReadOptionalText(record, "author", path, 200, document, issues);
            var notes = ReadOptionalText(record, "notes", path, null, document, issues);
            var sourceDescription = ReadOptionalText(record, "source_description", path, null, document, issues);
            var price = ReadOptionalPrice(record, "price", path, document, issues);
            var currency = ReadOptionalText(record, "currency", path, 3, document, issues);
            currency = currency?.ToUpperInvariant();
            ValidatePriceAndCurrency(price, currency, path, document, issues);
            var currentKnownVersion = ReadOptionalText(record, "current_known_version", path, Plugin.CurrentKnownVersionMaxLength, document, issues);
            var lastPublishedDate = ReadOptionalDate(record, "last_published_date", path, required: false, document, issues);
            var lastCheckedDateIsAbsent = IsFieldAbsentOrNull(record, "last_checked_date");
            var lastCheckedDate = ReadOptionalDate(record, "last_checked_date", path, required: false, document, issues);
            if (lastCheckedDateIsAbsent)
            {
                lastCheckedDate = DateOnly.MinValue;
            }

            var iconMediaId = ReadOptionalIdentifier(record, "icon_media_id", path, document, issues);
            var createdAtIsAbsent = IsFieldAbsentOrNull(record, "created_at");
            var updatedAtIsAbsent = IsFieldAbsentOrNull(record, "updated_at");
            var createdAt = ReadOptionalTimestamp(record, "created_at", path, required: false, document, issues);
            var updatedAt = ReadOptionalTimestamp(record, "updated_at", path, required: false, document, issues);
            if (createdAtIsAbsent)
            {
                createdAt = updatedAt ?? DateTimeOffset.UnixEpoch;
            }

            if (updatedAtIsAbsent)
            {
                updatedAt = createdAt ?? DateTimeOffset.UnixEpoch;
            }

            if (createdAt.HasValue && updatedAt.HasValue && updatedAt.Value < createdAt.Value)
            {
                AddInvalidField(issues, $"{path}.updated_at", "updated_at must not precede created_at.");
            }

            result.Plugins.Add(new CatalogContentPluginState(
                id,
                name ?? $"Plugin #{index + 1}",
                slug,
                iconMediaId,
                lastCheckedDate,
                createdAt,
                updatedAt,
                path,
                issues));

            if (!HasErrors(issues) && id.HasValue && name is not null && slug is not null
                && lastCheckedDate.HasValue && createdAt.HasValue && updatedAt.HasValue)
            {
                Plugin plugin;
                try
                {
                    plugin = new Plugin(id.Value, name, slug, description,
                        currentKnownVersion, lastPublishedDate, createdAt.Value, updatedAt.Value, scriptName);
                }
                catch (ArgumentException exception)
                {
                    AddInvalidField(issues, $"{path}.script_name", exception.Message);
                    continue;
                }

                plugin.SetLibraryDetails(author, notes, sourceDescription, price, currency);
                plugin.RestoreLastCheckedDate(lastCheckedDate.Value);
                result.Prepared.Plugins.Add(plugin);
            }
        }

        // Ambiguous identities inside one archive require operator correction.
        foreach (var duplicates in result.Prepared.Plugins
                     .Where(plugin => plugin.ScriptName is not null)
                     .GroupBy(plugin => plugin.ScriptName!, StringComparer.OrdinalIgnoreCase)
                     .Where(group => group.Count() > 1))
        {
            foreach (var duplicate in duplicates)
            {
                var state = result.Plugins.First(plugin => plugin.Id == duplicate.Id);
                AddInvalidField(state.Issues, $"{state.Path}.script_name",
                    "Another plugin in this archive has the same script_name.");
            }
        }
    }

    private static void NormalizeSources(
        IReadOnlyList<CatalogContentRecord> records,
        bool isZip,
        CatalogContentDocument document,
        CatalogContentNormalizationResult result)
    {
        for (var index = 0; index < records.Count; index++)
        {
            var path = $"plugin_sources[{index}]";
            var issues = new List<CatalogRestorePreviewIssue>();
            var record = RequireRecord(records[index], path, document, issues);
            ReportUnknownFields(record, SourceFields, path, document, issues);

            var id = ReadEntityIdentifier(record, "id", path, isZip, document, issues);
            var pluginId = ReadRequiredIdentifier(record, "plugin_id", path, document, issues);
            var siteId = ReadOptionalIdentifier(record, "site_id", path, document, issues);
            var url = ReadRequiredHttpUrl(record, "url", path, PluginSource.UrlMaxLength, document, issues);
            var label = ReadOptionalText(record, "label", path, PluginSource.LabelMaxLength, document, issues);

            result.Sources.Add(new CatalogContentRecordState(id, pluginId, siteId, null, null, path, issues));
            if (!HasErrors(issues) && id.HasValue && pluginId.HasValue && url is not null)
            {
                result.Prepared.Sources.Add(new PluginSource(id.Value, pluginId.Value, siteId, url, label));
            }
        }
    }

    private static void NormalizeMedia(
        IReadOnlyList<CatalogContentRecord> records,
        bool isZip,
        CatalogContentDocument document,
        CatalogContentNormalizationResult result)
    {
        for (var index = 0; index < records.Count; index++)
        {
            var path = $"plugin_media[{index}]";
            var issues = new List<CatalogRestorePreviewIssue>();
            var record = RequireRecord(records[index], path, document, issues);
            ReportUnknownFields(record, MediaFields, path, document, issues);

            var id = ReadEntityIdentifier(record, "id", path, isZip, document, issues);
            var pluginId = ReadRequiredIdentifier(record, "plugin_id", path, document, issues);
            var kind = ReadMediaKind(record, path, document, issues);
            var caption = ReadOptionalText(record, "caption", path, PluginMedia.CaptionMaxLength, document, issues);
            var sortOrder = ReadSortOrder(record, path, document, issues);
            var storageKey = ReadStorageKey(record, path, document, issues);
            var externalUrl = ReadExternalUrl(record, path, document, issues);
            var contentType = ReadOptionalText(record, "content_type", path, PluginMedia.ContentTypeMaxLength, document, issues);

            if ((storageKey is null) == (externalUrl is null))
            {
                issues.Add(new CatalogRestorePreviewIssue(
                    CatalogRestorePreviewIssueCategory.InvalidMedia,
                    path,
                    "Exactly one of storage_key or external_url must be set."));
            }

            result.Media.Add(new CatalogContentRecordState(id, pluginId, null, storageKey, kind, path, issues, sortOrder, contentType));
            if (!HasErrors(issues) && id.HasValue && pluginId.HasValue && kind.HasValue && sortOrder.HasValue)
            {
                result.Prepared.Media.Add(new PluginMedia(
                    id.Value, pluginId.Value, kind.Value, caption, sortOrder.Value,
                    storageKey, externalUrl, contentType));
            }
        }
    }

    private static void NormalizeSites(
        IReadOnlyList<CatalogContentRecord> records,
        bool isZip,
        CatalogContentDocument document,
        CatalogContentNormalizationResult result)
    {
        for (var index = 0; index < records.Count; index++)
        {
            var path = $"sites[{index}]";
            var issues = new List<CatalogRestorePreviewIssue>();
            var record = RequireRecord(records[index], path, document, issues);
            ReportUnknownFields(record, SiteFields, path, document, issues);

            var id = ReadEntityIdentifier(record, "id", path, isZip, document, issues);
            var name = ReadRequiredText(record, "name", path, 200, document, issues);
            var baseUrl = ReadOptionalHttpUrl(record, "base_url", path, 2048, document, issues);
            result.Sites.Add(new CatalogContentRecordState(id, null, null, null, null, path, issues));
            if (!HasErrors(issues) && id.HasValue && name is not null)
            {
                result.Prepared.Sites.Add(new Site { Id = id.Value, Name = name, BaseUrl = baseUrl });
            }
        }
    }

    private static void NormalizeTags(
        IReadOnlyList<CatalogContentRecord> records,
        bool isZip,
        CatalogContentDocument document,
        CatalogContentNormalizationResult result)
    {
        for (var index = 0; index < records.Count; index++)
        {
            var path = $"tags[{index}]";
            var issues = new List<CatalogRestorePreviewIssue>();
            var record = RequireRecord(records[index], path, document, issues);
            ReportUnknownFields(record, TagFields, path, document, issues);

            var id = ReadEntityIdentifier(record, "id", path, isZip, document, issues);
            var name = ReadRequiredText(record, "name", path, 200, document, issues);
            var colorIsAbsent = IsFieldAbsentOrNull(record, "color");
            var color = ReadOptionalText(record, "color", path, 7, document, issues);
            if (colorIsAbsent)
            {
                color = DefaultTagColor;
            }
            else if (color is null)
            {
                AddInvalidField(issues, $"{path}.color", "color must use the #RRGGBB format.");
            }

            if (color is not null && !Regex.IsMatch(color, "^#[0-9a-fA-F]{6}$", RegexOptions.CultureInvariant))
            {
                AddInvalidField(issues, $"{path}.color", "color must use the #RRGGBB format.");
            }

            result.Tags.Add(new CatalogContentRecordState(id, null, null, null, null, path, issues));
            if (!HasErrors(issues) && id.HasValue && name is not null && color is not null)
            {
                result.Prepared.Tags.Add(new Tag { Id = id.Value, Name = name, Color = color });
            }
        }
    }

    private static void NormalizeFolders(
        IReadOnlyList<CatalogContentRecord> records,
        bool isZip,
        CatalogContentDocument document,
        CatalogContentNormalizationResult result)
    {
        for (var index = 0; index < records.Count; index++)
        {
            var path = $"folders[{index}]";
            var issues = new List<CatalogRestorePreviewIssue>();
            var record = RequireRecord(records[index], path, document, issues);
            ReportUnknownFields(record, FolderFields, path, document, issues);

            var id = ReadEntityIdentifier(record, "id", path, isZip, document, issues);
            var name = ReadRequiredText(record, "name", path, 200, document, issues);
            result.Folders.Add(new CatalogContentRecordState(id, null, null, null, null, path, issues));
            if (!HasErrors(issues) && id.HasValue && name is not null)
            {
                result.Prepared.Folders.Add(new Folder { Id = id.Value, Name = name });
            }
        }
    }

    private static void NormalizePluginTags(
        IReadOnlyList<CatalogContentRecord> records,
        CatalogContentDocument document,
        CatalogContentNormalizationResult result)
    {
        for (var index = 0; index < records.Count; index++)
        {
            var path = $"plugin_tags[{index}]";
            var issues = new List<CatalogRestorePreviewIssue>();
            var record = RequireRecord(records[index], path, document, issues);
            ReportUnknownFields(record, PluginTagFields, path, document, issues);

            var pluginId = ReadRequiredIdentifier(record, "plugin_id", path, document, issues);
            var tagId = ReadRequiredIdentifier(record, "tag_id", path, document, issues);
            result.PluginTags.Add(new CatalogContentRecordState(null, pluginId, tagId, null, null, path, issues));
            if (!HasErrors(issues) && pluginId.HasValue && tagId.HasValue)
            {
                result.Prepared.PluginTags.Add((pluginId.Value, tagId.Value));
            }
        }
    }

    private static void NormalizePluginFolders(
        IReadOnlyList<CatalogContentRecord> records,
        CatalogContentDocument document,
        CatalogContentNormalizationResult result)
    {
        for (var index = 0; index < records.Count; index++)
        {
            var path = $"plugin_folders[{index}]";
            var issues = new List<CatalogRestorePreviewIssue>();
            var record = RequireRecord(records[index], path, document, issues);
            ReportUnknownFields(record, PluginFolderFields, path, document, issues);

            var pluginId = ReadRequiredIdentifier(record, "plugin_id", path, document, issues);
            var folderId = ReadRequiredIdentifier(record, "folder_id", path, document, issues);
            result.PluginFolders.Add(new CatalogContentRecordState(null, pluginId, folderId, null, null, path, issues));
            if (!HasErrors(issues) && pluginId.HasValue && folderId.HasValue)
            {
                result.Prepared.PluginFolders.Add((pluginId.Value, folderId.Value));
            }
        }
    }

    private static CatalogContentRecord RequireRecord(
        CatalogContentRecord? record,
        string path,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        if (record is not null)
        {
            record.Fields ??= [];
            return record;
        }

        AddInvalidField(issues, path, "A transfer record must be a JSON object.");
        return new CatalogContentRecord();
    }

    private static void ReportUnknownFields(
        CatalogContentRecord record,
        ISet<string> knownFields,
        string path,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        foreach (var field in record.Fields.Keys.Where(name => !knownFields.Contains(name)).OrderBy(name => name, StringComparer.Ordinal))
        {
            AddUnmappedField(issues, $"{path}.{field}");
        }
    }

    private static Guid? ReadEntityIdentifier(
        CatalogContentRecord record,
        string field,
        string path,
        bool isZip,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        if (!TryGetValue(record, field, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            if (isZip)
            {
                AddMissingField(issues, $"{path}.{field}", $"{field} is required for a ZIP restore.");
                return null;
            }

            return Guid.NewGuid();
        }

        return ReadGuidValue(value, field, path, document, issues);
    }

    private static Guid? ReadRequiredIdentifier(
        CatalogContentRecord record,
        string field,
        string path,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        if (!TryGetValue(record, field, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            AddMissingField(issues, $"{path}.{field}", $"{field} is required.");
            return null;
        }

        return ReadGuidValue(value, field, path, document, issues);
    }

    private static Guid? ReadOptionalIdentifier(
        CatalogContentRecord record,
        string field,
        string path,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        if (!TryGetValue(record, field, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return ReadGuidValue(value, field, path, document, issues);
    }

    private static Guid? ReadGuidValue(
        JsonElement value,
        string field,
        string path,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        if (value.ValueKind != JsonValueKind.String
            || !Guid.TryParse(value.GetString(), out var identifier)
            || identifier == Guid.Empty)
        {
            AddInvalidField(issues, $"{path}.{field}", $"{field} must be a non-empty UUID.");
            return null;
        }

        return identifier;
    }

    private static string? ReadRequiredText(
        CatalogContentRecord record,
        string field,
        string path,
        int maximumLength,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        if (!TryGetValue(record, field, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            AddMissingField(issues, $"{path}.{field}", $"{field} is required.");
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            AddInvalidField(issues, $"{path}.{field}", $"{field} must be a string.");
            return null;
        }

        var text = value.GetString();
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Length > maximumLength)
        {
            AddInvalidField(issues, $"{path}.{field}", $"{field} must contain 1 to {maximumLength} characters.");
            return null;
        }

        return text.Trim();
    }

    private static string? ReadOptionalText(
        CatalogContentRecord record,
        string field,
        string path,
        int? maximumLength,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        if (!TryGetValue(record, field, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            AddInvalidField(issues, $"{path}.{field}", $"{field} must be a string or null.");
            return null;
        }

        var text = value.GetString();
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var normalized = text.Trim();
        if (maximumLength.HasValue && normalized.Length > maximumLength.Value)
        {
            AddInvalidField(issues, $"{path}.{field}", $"{field} must not exceed {maximumLength.Value} characters.");
            return null;
        }

        return normalized;
    }

    private static string? ReadOptionalScriptName(
        CatalogContentRecord record, string path, List<CatalogRestorePreviewIssue> issues)
    {
        if (!TryGetValue(record, "script_name", out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            AddInvalidField(issues, $"{path}.script_name", "script_name must be a string or null.");
            return null;
        }

        var name = value.GetString();
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        if (name.Length > Plugin.ScriptNameMaxLength)
        {
            AddInvalidField(issues, $"{path}.script_name", "script_name must not exceed 200 characters.");
            return null;
        }

        return name;
    }

    private static decimal? ReadOptionalPrice(
        CatalogContentRecord record,
        string field,
        string path,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        if (!TryGetValue(record, field, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out var price)
            || price < 0 || price > 9999999999999999.99m || decimal.Round(price, 2) != price)
        {
            AddInvalidField(issues, $"{path}.{field}", "price must be a non-negative decimal with at most two fractional digits.");
            return null;
        }

        return price;
    }

    private static void ValidatePriceAndCurrency(
        decimal? price,
        string? currency,
        string path,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        if (price.HasValue != (currency is not null))
        {
            AddInvalidField(issues, $"{path}.price", "price and currency must be provided together.");
            return;
        }

        if (currency is not null && (currency.Length != 3 || currency.Any(character => character is < 'A' or > 'Z')))
        {
            AddInvalidField(issues, $"{path}.currency", "currency must contain three uppercase Latin letters.");
        }
    }

    private static DateOnly? ReadOptionalDate(
        CatalogContentRecord record,
        string field,
        string path,
        bool required,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        if (!TryGetValue(record, field, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            if (required)
            {
                AddMissingField(issues, $"{path}.{field}", $"{field} is required for a ZIP restore.");
            }

            return null;
        }

        if (value.ValueKind != JsonValueKind.String
            || !DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            AddInvalidField(issues, $"{path}.{field}", $"{field} must use the ISO calendar date format YYYY-MM-DD.");
            return null;
        }

        return date;
    }

    private static DateTimeOffset? ReadOptionalTimestamp(
        CatalogContentRecord record,
        string field,
        string path,
        bool required,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        if (!TryGetValue(record, field, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            if (required)
            {
                AddMissingField(issues, $"{path}.{field}", $"{field} is required for a ZIP restore.");
            }

            return null;
        }

        var text = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (text is null || !HasTimeZoneOffset(text)
            || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var timestamp))
        {
            AddInvalidField(issues, $"{path}.{field}", $"{field} must be an ISO 8601 timestamp with an offset.");
            return null;
        }

        return timestamp.ToUniversalTime();
    }

    private static bool HasTimeZoneOffset(string text)
    {
        var timeIndex = text.IndexOf('T');
        return timeIndex >= 0
            && (text.EndsWith("Z", StringComparison.OrdinalIgnoreCase)
                || text.IndexOf('+', timeIndex) > timeIndex
                || text.IndexOf('-', timeIndex) > timeIndex);
    }

    private static string? ReadRequiredHttpUrl(
        CatalogContentRecord record,
        string field,
        string path,
        int maximumLength,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        var text = ReadRequiredText(record, field, path, maximumLength, document, issues);
        if (text is null)
        {
            return null;
        }

        return NormalizeHttpUrl(text, field, path, maximumLength, document, issues);
    }

    private static string? ReadOptionalHttpUrl(
        CatalogContentRecord record,
        string field,
        string path,
        int maximumLength,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        var text = ReadOptionalText(record, field, path, maximumLength, document, issues);
        return text is null ? null : NormalizeHttpUrl(text, field, path, maximumLength, document, issues);
    }

    private static string? NormalizeHttpUrl(
        string text,
        string field,
        string path,
        int maximumLength,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            AddInvalidField(issues, $"{path}.{field}", $"{field} must be an absolute HTTP or HTTPS URL.");
            return null;
        }

        if (uri.AbsoluteUri.Length > maximumLength)
        {
            AddInvalidField(issues, $"{path}.{field}", $"{field} must not exceed {maximumLength} characters.");
            return null;
        }

        return uri.AbsoluteUri;
    }

    private static PluginMediaKind? ReadMediaKind(
        CatalogContentRecord record,
        string path,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        var text = ReadRequiredText(record, "kind", path, 32, document, issues);
        if (text is null || !Enum.TryParse<PluginMediaKind>(text, ignoreCase: true, out var kind)
            || !Enum.IsDefined(kind))
        {
            if (text is not null)
            {
                AddInvalidField(issues, $"{path}.kind", "kind must be a supported plugin media kind.");
            }

            return null;
        }

        return kind;
    }

    private static int? ReadSortOrder(
        CatalogContentRecord record,
        string path,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        if (!TryGetValue(record, "sort_order", out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return 0;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var sortOrder) || sortOrder < 0)
        {
            AddInvalidField(issues, $"{path}.sort_order", "sort_order must be a non-negative integer.");
            return null;
        }

        return sortOrder;
    }

    private static string? ReadStorageKey(
        CatalogContentRecord record,
        string path,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        var storageKey = ReadOptionalText(record, "storage_key", path, PluginMedia.StorageKeyMaxLength, document, issues);
        if (storageKey is null)
        {
            return null;
        }

        if (storageKey.StartsWith('/')
            || storageKey.StartsWith('\\')
            || storageKey.Contains('\\')
            || storageKey.Contains(':')
            || storageKey.Any(char.IsControl)
            || storageKey.Split('/', StringSplitOptions.None)
                .Any(segment => string.IsNullOrWhiteSpace(segment) || segment is "." or ".."))
        {
            AddInvalidField(issues, $"{path}.storage_key", "storage_key must be a portable relative path using forward slashes.");
            return null;
        }

        return storageKey;
    }

    private static string? ReadExternalUrl(
        CatalogContentRecord record,
        string path,
        CatalogContentDocument document,
        List<CatalogRestorePreviewIssue> issues)
    {
        var externalUrl = ReadOptionalText(record, "external_url", path, PluginMedia.ExternalUrlMaxLength, document, issues);
        return externalUrl is null
            ? null
            : NormalizeHttpUrl(externalUrl, "external_url", path, PluginMedia.ExternalUrlMaxLength, document, issues);
    }

    private static string CreateSlug(string? name)
    {
        var slug = Regex.Replace(name?.Trim().ToLowerInvariant() ?? string.Empty, "[^a-z0-9]+", "-").Trim('-');
        if (slug.Length > Plugin.SlugMaxLength)
        {
            slug = slug[..Plugin.SlugMaxLength].TrimEnd('-');
        }

        return slug.Length == 0 ? "plugin" : slug;
    }

    private static bool TryGetValue(CatalogContentRecord record, string field, out JsonElement value)
    {
        return record.Fields.TryGetValue(field, out value);
    }

    private static bool IsFieldAbsentOrNull(CatalogContentRecord record, string field)
    {
        return !TryGetValue(record, field, out var value) || value.ValueKind == JsonValueKind.Null;
    }

    private static bool HasErrors(IEnumerable<CatalogRestorePreviewIssue> issues) =>
        issues.Any(issue => issue.IsError);

    private static void AddUnmappedField(
        List<CatalogRestorePreviewIssue> issues,
        string path)
    {
        issues.Add(new CatalogRestorePreviewIssue(
            CatalogRestorePreviewIssueCategory.UnmappedField,
            path,
            "The field is not mapped by the current catalog model."));
    }

    private static void AddInvalidField(
        List<CatalogRestorePreviewIssue> issues,
        string path,
        string message)
    {
        issues.Add(new CatalogRestorePreviewIssue(
            CatalogRestorePreviewIssueCategory.InvalidField,
            path,
            message));
    }

    private static void AddMissingField(List<CatalogRestorePreviewIssue> issues, string path, string message)
    {
        issues.Add(new CatalogRestorePreviewIssue(
            CatalogRestorePreviewIssueCategory.MissingRequiredField,
            path,
            message));
    }
}
