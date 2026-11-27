using RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;
using System.IO.Compression;
using System.Text.Json;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;

internal sealed class CatalogContentPreviewInputReader
{
    internal const int MaximumRequestBytes = CatalogContentArchiveLimits.MaximumArchiveBytes;
    private readonly IPluginMediaContentValidator _mediaContentValidator;

    public CatalogContentPreviewInputReader(IPluginMediaContentValidator mediaContentValidator)
    {
        _mediaContentValidator = mediaContentValidator ?? throw new ArgumentNullException(nameof(mediaContentValidator));
    }

    public async Task<CatalogContentPreviewInput> ReadAsync(
        Stream content,
        string? contentType,
        CancellationToken cancellationToken,
        bool retainOriginals = false)
    {
        ArgumentNullException.ThrowIfNull(content);

        var requestBytes = await ReadBoundedAsync(
            content,
            CatalogContentArchiveLimits.MaximumArchiveBytes,
            cancellationToken);
        var mediaType = GetMediaType(contentType);

        return mediaType switch
        {
            "application/json" => new CatalogContentPreviewInput(
                DeserializeDocument(requestBytes),
                isZip: false,
                new HashSet<string>(StringComparer.Ordinal),
                new Dictionary<string, ValidatedPluginMediaContent>(StringComparer.Ordinal),
                new Dictionary<string, string>(StringComparer.Ordinal)),
            "application/zip" => ReadArchive(requestBytes, cancellationToken, retainOriginals),
            _ => throw new CatalogContentInputException(
                CatalogContentInputFailureKind.UnsupportedMediaType,
                "Only application/json and application/zip catalog transfer inputs are supported.")
        };
    }

    private CatalogContentPreviewInput ReadArchive(byte[] archiveBytes, CancellationToken cancellationToken, bool retainOriginals)
    {
        try
        {
            using var archiveStream = new MemoryStream(archiveBytes, writable: false);
            using var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read, leaveOpen: false);

            if (archive.Entries.Count > CatalogContentArchiveLimits.MaximumArchiveEntries)
            {
                throw new CatalogContentInputException(
                    CatalogContentInputFailureKind.TooLarge,
                    "The ZIP archive contains too many entries.");
            }

            var entryNames = new HashSet<string>(StringComparer.Ordinal);
            var mediaStorageKeys = new HashSet<string>(StringComparer.Ordinal);
            var mediaEntries = new List<(string StorageKey, ZipArchiveEntry Entry)>();
            ZipArchiveEntry? catalogEntry = null;
            long declaredExpandedBytes = 0;

            foreach (var entry in archive.Entries)
            {
                ValidateEntryName(entry.FullName);

                if (!entryNames.Add(entry.FullName))
                {
                    throw new CatalogContentInputException(
                        CatalogContentInputFailureKind.Invalid,
                        "The ZIP archive contains duplicate entry names.");
                }

                declaredExpandedBytes = checked(declaredExpandedBytes + entry.Length);
                if (declaredExpandedBytes > CatalogContentArchiveLimits.MaximumArchiveExpandedBytes)
                {
                    throw new CatalogContentInputException(
                        CatalogContentInputFailureKind.TooLarge,
                        "The ZIP archive exceeds the expanded data limit.");
                }

                if (entry.FullName == "catalog.json")
                {
                    if (entry.Length > CatalogContentArchiveLimits.MaximumCatalogBytes || catalogEntry is not null)
                    {
                        throw new CatalogContentInputException(
                            entry.Length > CatalogContentArchiveLimits.MaximumCatalogBytes
                                ? CatalogContentInputFailureKind.TooLarge
                                : CatalogContentInputFailureKind.Invalid,
                            entry.Length > CatalogContentArchiveLimits.MaximumCatalogBytes
                                ? "catalog.json exceeds the size limit."
                                : "The ZIP archive must contain exactly one catalog.json entry.");
                    }

                    catalogEntry = entry;
                    continue;
                }

                if (!entry.FullName.StartsWith("media/", StringComparison.Ordinal))
                {
                    throw new CatalogContentInputException(
                        CatalogContentInputFailureKind.Invalid,
                        "The ZIP archive contains an unexpected entry.");
                }

                var storageKey = entry.FullName["media/".Length..];
                if (!IsSafeStorageKey(storageKey))
                {
                    throw new CatalogContentInputException(
                        CatalogContentInputFailureKind.Invalid,
                        "The ZIP archive contains an unsafe media entry.");
                }

                if (entry.Length > CatalogContentArchiveLimits.MaximumMediaEntryBytes)
                {
                    throw new CatalogContentInputException(
                        CatalogContentInputFailureKind.TooLarge,
                        "A ZIP media entry exceeds the size limit.");
                }

                if (!mediaStorageKeys.Add(storageKey))
                {
                    throw new CatalogContentInputException(
                        CatalogContentInputFailureKind.Invalid,
                        "The ZIP archive contains duplicate media entries.");
                }

                mediaEntries.Add((storageKey, entry));
            }

            if (catalogEntry is null)
            {
                throw new CatalogContentInputException(
                    CatalogContentInputFailureKind.Invalid,
                    "The ZIP archive does not contain catalog.json.");
            }

            var expandedData = new CatalogExpandedDataLimit();
            var catalogBytes = ReadCatalogEntry(catalogEntry, expandedData);
            var mediaValidation = ReadMediaEntries(mediaEntries, expandedData, cancellationToken, retainOriginals);
            return new CatalogContentPreviewInput(
                DeserializeDocument(catalogBytes),
                isZip: true,
                mediaStorageKeys,
                mediaValidation.Results,
                mediaValidation.Failures,
                mediaValidation.Originals);
        }
        catch (CatalogContentInputException)
        {
            throw;
        }
        catch (OverflowException exception)
        {
            throw new CatalogContentInputException(
                CatalogContentInputFailureKind.TooLarge,
                "The ZIP archive exceeds the expanded data limit.",
                exception);
        }
        catch (InvalidDataException exception)
        {
            throw new CatalogContentInputException(
                CatalogContentInputFailureKind.Invalid,
                "The ZIP archive could not be read.",
                exception);
        }
    }

    private static void ValidateEntryName(string entryName)
    {
        if (string.IsNullOrWhiteSpace(entryName)
            || entryName.EndsWith('/')
            || entryName.StartsWith('/')
            || entryName.StartsWith('\\')
            || entryName.Contains('\\')
            || entryName.Contains(':')
            || entryName.Any(char.IsControl))
        {
            throw new CatalogContentInputException(
                CatalogContentInputFailureKind.Invalid,
                "The ZIP archive contains an unsafe entry name.");
        }

        var segments = entryName.Split('/', StringSplitOptions.None);
        if (segments.Any(segment => string.IsNullOrWhiteSpace(segment) || segment is "." or ".."))
        {
            throw new CatalogContentInputException(
                CatalogContentInputFailureKind.Invalid,
                "The ZIP archive contains an unsafe entry name.");
        }
    }

    private static bool IsSafeStorageKey(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey)
            || storageKey.Length > PluginMedia.StorageKeyMaxLength
            || storageKey.StartsWith('/')
            || storageKey.StartsWith('\\')
            || storageKey.Contains('\\')
            || storageKey.Contains(':')
            || storageKey.Any(char.IsControl))
        {
            return false;
        }

        return storageKey.Split('/', StringSplitOptions.None)
            .All(segment => !string.IsNullOrWhiteSpace(segment) && segment is not "." and not "..");
    }

    private static CatalogContentDocument DeserializeDocument(byte[] documentBytes)
    {
        try
        {
            var document = JsonSerializer.Deserialize<CatalogContentDocument>(documentBytes);
            if (document is null)
            {
                throw new CatalogContentInputException(
                    CatalogContentInputFailureKind.Invalid,
                    "The catalog document is empty.");
            }

            NormalizeCollections(document);
            return document;
        }
        catch (CatalogContentInputException)
        {
            throw;
        }
        catch (JsonException exception)
        {
            throw new CatalogContentInputException(
                CatalogContentInputFailureKind.Invalid,
                "The catalog document could not be read as JSON.",
                exception);
        }
    }

    private static void NormalizeCollections(CatalogContentDocument document)
    {
        document.Plugins ??= [];
        document.PluginSources ??= [];
        document.PluginMedia ??= [];
        document.Sites ??= [];
        document.Tags ??= [];
        document.Folders ??= [];
        document.PluginTags ??= [];
        document.PluginFolders ??= [];
        document.AdditionalFields ??= [];
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream source, int maximumBytes, CancellationToken cancellationToken)
    {
        var buffer = new byte[CatalogContentArchiveLimits.BufferSize];
        using var output = new MemoryStream();

        while (true)
        {
            var read = await source.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (read == 0)
            {
                return output.ToArray();
            }

            WriteBounded(output, buffer.AsSpan(0, read), maximumBytes);
        }
    }

    private static byte[] ReadCatalogEntry(ZipArchiveEntry catalogEntry, CatalogExpandedDataLimit expandedData)
    {
        using var catalogStream = catalogEntry.Open();
        var catalogBytes = ReadBounded(catalogStream, CatalogContentArchiveLimits.MaximumCatalogBytes, expandedData);
        if (catalogBytes.Length != catalogEntry.Length)
        {
            throw new InvalidDataException("The catalog.json entry length does not match its contents.");
        }

        return catalogBytes;
    }

    private (IReadOnlyDictionary<string, ValidatedPluginMediaContent> Results, IReadOnlyDictionary<string, string> Failures, IReadOnlyDictionary<string, byte[]> Originals) ReadMediaEntries(
        IReadOnlyList<(string StorageKey, ZipArchiveEntry Entry)> mediaEntries,
        CatalogExpandedDataLimit expandedData,
        CancellationToken cancellationToken,
        bool retainOriginals)
    {
        var originals = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var results = new Dictionary<string, ValidatedPluginMediaContent>(StringComparer.Ordinal);
        var failures = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (storageKey, entry) in mediaEntries)
        {
            try
            {
                var mediaBytes = ReadMediaEntryToEnd(entry, expandedData);
                using var content = new MemoryStream(mediaBytes, writable: false);
                results.Add(storageKey, _mediaContentValidator.Validate(content, cancellationToken));
                if (retainOriginals)
                {
                    originals.Add(storageKey, mediaBytes);
                }
            }
            catch (CatalogContentInputException)
            {
                throw;
            }
            catch (PluginMediaContentValidationException exception)
            {
                failures.Add(storageKey, exception.Message);
            }
            catch (InvalidDataException)
            {
                failures.Add(storageKey, "The ZIP media entry could not be read completely.");
            }
            catch (IOException)
            {
                failures.Add(storageKey, "The ZIP media entry could not be read completely.");
            }
        }

        return (results, failures, originals);
    }

    private static byte[] ReadMediaEntryToEnd(ZipArchiveEntry entry, CatalogExpandedDataLimit expandedData)
    {
        using var stream = entry.Open();
        var mediaBytes = ReadBounded(stream, CatalogContentArchiveLimits.MaximumMediaEntryBytes, expandedData);

        if (mediaBytes.Length != entry.Length)
        {
            throw new InvalidDataException("The ZIP media entry length does not match its contents.");
        }

        return mediaBytes;
    }

    private static byte[] ReadBounded(Stream source, int maximumBytes, CatalogExpandedDataLimit expandedData)
    {
        var buffer = new byte[CatalogContentArchiveLimits.BufferSize];
        using var output = new MemoryStream();

        while (true)
        {
            var read = source.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                return output.ToArray();
            }

            WriteBounded(output, buffer.AsSpan(0, read), maximumBytes);
            expandedData.Add(read);
        }
    }

    private static void WriteBounded(MemoryStream output, ReadOnlySpan<byte> bytes, int maximumBytes)
    {
        if (bytes.Length > maximumBytes - output.Length)
        {
            throw new CatalogContentInputException(
                CatalogContentInputFailureKind.TooLarge,
                "The catalog transfer input exceeds the size limit.");
        }

        output.Write(bytes);
    }

    private static string GetMediaType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return string.Empty;
        }

        var separatorIndex = contentType.IndexOf(';');
        var mediaType = separatorIndex >= 0 ? contentType[..separatorIndex] : contentType;
        return mediaType.Trim().ToLowerInvariant();
    }
}
