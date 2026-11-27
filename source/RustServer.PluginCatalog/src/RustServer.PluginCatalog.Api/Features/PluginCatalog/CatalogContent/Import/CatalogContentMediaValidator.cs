using RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;

internal sealed class CatalogContentMediaValidator
{
    public void Validate(CatalogContentPreviewInput input, CatalogContentNormalizationResult normalized)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(normalized);

        var localMedia = normalized.Media
            .Where(media => media.StorageKey is not null)
            .ToList();

        foreach (var duplicateStorageKey in localMedia
                     .GroupBy(media => media.StorageKey!, StringComparer.Ordinal)
                     .Where(group => group.Count() > 1))
        {
            foreach (var media in duplicateStorageKey)
            {
                media.Issues.Add(new CatalogRestorePreviewIssue(
                    CatalogRestorePreviewIssueCategory.InvalidMedia,
                    $"{media.Path}.storage_key",
                    "Multiple media records use the same local storage_key."));
            }
        }

        foreach (var media in localMedia)
        {
            var mediaPath = $"{media.Path}.storage_key";
            ValidateCurrentLocalStorageOwnership(media, mediaPath);
            if (!input.IsZip)
            {
                media.Issues.Add(new CatalogRestorePreviewIssue(
                    CatalogRestorePreviewIssueCategory.MissingMedia,
                    mediaPath,
                    "Standalone JSON does not contain the local media bytes required by storage_key."));
                continue;
            }

            if (!input.ArchiveMediaStorageKeys.Contains(media.StorageKey!))
            {
                media.Issues.Add(new CatalogRestorePreviewIssue(
                    CatalogRestorePreviewIssueCategory.MissingMedia,
                    mediaPath,
                    "The ZIP archive does not contain media/{storage_key} for this local media record."));
            }
            else if (input.ArchiveMediaReadFailures.TryGetValue(media.StorageKey!, out var readFailure))
            {
                media.Issues.Add(new CatalogRestorePreviewIssue(
                    CatalogRestorePreviewIssueCategory.InvalidMedia,
                    mediaPath,
                    readFailure));
            }
            else if (input.ArchiveMediaValidationResults.TryGetValue(media.StorageKey!, out var validatedContent))
            {
                ValidateCurrentLocalMediaFormat(media, mediaPath, validatedContent);
            }
            else
            {
                media.Issues.Add(new CatalogRestorePreviewIssue(
                    CatalogRestorePreviewIssueCategory.InvalidMedia,
                    mediaPath,
                    "The ZIP media entry could not be validated."));
            }
        }

        if (!input.IsZip)
        {
            return;
        }

        var knownStorageKeys = new HashSet<string>(
            localMedia.Select(media => media.StorageKey!),
            StringComparer.Ordinal);
        foreach (var storageKey in input.ArchiveMediaStorageKeys.Where(key => !knownStorageKeys.Contains(key)))
        {
            var message = input.ArchiveMediaReadFailures.TryGetValue(storageKey, out var readFailure)
                ? readFailure
                : "The ZIP archive contains a media file that is not referenced by plugin_media.storage_key.";
            normalized.GlobalIssues.Add(new CatalogRestorePreviewIssue(
                CatalogRestorePreviewIssueCategory.InvalidMedia,
                $"media/{storageKey}",
                message));
        }
    }

    private static void ValidateCurrentLocalStorageOwnership(
        CatalogContentRecordState media,
        string mediaPath)
    {
        if (!media.Id.HasValue || !media.PluginId.HasValue || media.StorageKey is null)
        {
            return;
        }

        var expectedPrefix = $"{media.PluginId.Value:D}/{media.Id.Value:D}/original.";
        if (!media.StorageKey.StartsWith(expectedPrefix, StringComparison.Ordinal)
            || media.StorageKey.Length == expectedPrefix.Length
            || media.StorageKey.Count(character => character == '/') != 2)
        {
            media.Issues.Add(new CatalogRestorePreviewIssue(
                CatalogRestorePreviewIssueCategory.InvalidMedia,
                mediaPath,
                "storage_key must use the current Local storage ownership form {plugin_id}/{media_id}/original.{extension}."));
        }
    }

    private static void ValidateCurrentLocalMediaFormat(
        CatalogContentRecordState media,
        string mediaPath,
        ValidatedPluginMediaContent validatedContent)
    {
        var extensionIndex = media.StorageKey!.LastIndexOf('.');
        var storageKeyExtension = extensionIndex < 0
            ? string.Empty
            : media.StorageKey[(extensionIndex + 1)..];
        if (!string.Equals(storageKeyExtension, validatedContent.Extension, StringComparison.Ordinal))
        {
            media.Issues.Add(new CatalogRestorePreviewIssue(
                CatalogRestorePreviewIssueCategory.InvalidMedia,
                mediaPath,
                "storage_key extension does not match the detected media format."));
        }

        if (media.ContentType is not null
            && !string.Equals(media.ContentType, validatedContent.ContentType, StringComparison.OrdinalIgnoreCase))
        {
            media.Issues.Add(new CatalogRestorePreviewIssue(
                CatalogRestorePreviewIssueCategory.InvalidMedia,
                $"{media.Path}.content_type",
                "content_type does not match the detected media format."));
        }
    }
}
