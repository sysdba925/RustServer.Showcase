using RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Ports;
using System.IO.Compression;
using System.Text.Json;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Export;

public sealed class ExportCatalogHandler
{
    private readonly ICatalogExportReader _reader;
    private readonly IPluginMediaStorage _mediaStorage;

    public ExportCatalogHandler(ICatalogExportReader reader, IPluginMediaStorage mediaStorage)
    {
        _reader = reader;
        _mediaStorage = mediaStorage;
    }

    public async Task<CatalogExportArchive> HandleAsync(CancellationToken cancellationToken)
    {
        var document = await _reader.ReadSnapshotAsync(cancellationToken);
        var localMedia = GetLocalMedia(document);
        if (localMedia.Count + 1 > CatalogContentArchiveLimits.MaximumArchiveEntries)
        {
            throw new InvalidOperationException("Too many files for a catalog export.");
        }

        var temporaryPath = Path.GetTempFileName();
        try
        {
            await WriteArchiveAsync(temporaryPath, document, localMedia, cancellationToken);
            var stream = new FileStream(
                temporaryPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                CatalogContentArchiveLimits.BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            return new CatalogExportArchive(stream, temporaryPath);
        }
        catch
        {
            File.Delete(temporaryPath);
            throw;
        }
    }

    private async Task WriteArchiveAsync(
        string path,
        CatalogContentDocument document,
        IReadOnlyList<(string Key, string? ContentType)> localMedia,
        CancellationToken cancellationToken)
    {
        await using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            var catalogBytes = JsonSerializer.SerializeToUtf8Bytes(
                document, new JsonSerializerOptions { WriteIndented = true });
            if (catalogBytes.Length > CatalogContentArchiveLimits.MaximumCatalogBytes)
            {
                throw new InvalidOperationException("catalog.json exceeds the export limit.");
            }

            var jsonEntry = archive.CreateEntry("catalog.json", CompressionLevel.Optimal);
            await using (var target = jsonEntry.Open())
            {
                await target.WriteAsync(catalogBytes, cancellationToken);
            }

            long expandedBytes = catalogBytes.Length;
            var buffer = new byte[CatalogContentArchiveLimits.BufferSize];
            foreach (var (key, contentType) in localMedia)
            {
                var content = await _mediaStorage.OpenReadAsync(
                    key,
                    PluginMediaStorageVariant.Original,
                    contentType ?? "application/octet-stream",
                    cancellationToken)
                    ?? throw new InvalidOperationException("A local original is unavailable for export.");

                await using var source = content.Stream;
                var entry = archive.CreateEntry(CreateEntryName(key), CompressionLevel.NoCompression);
                await using var target = entry.Open();
                long mediaBytes = 0;
                while (true)
                {
                    var read = await source.ReadAsync(buffer.AsMemory(), cancellationToken);
                    if (read == 0)
                    {
                        break;
                    }

                    mediaBytes += read;
                    expandedBytes += read;
                    if (mediaBytes > CatalogContentArchiveLimits.MaximumMediaEntryBytes
                        || expandedBytes > CatalogContentArchiveLimits.MaximumArchiveExpandedBytes)
                    {
                        throw new InvalidOperationException("Export exceeds the supported media or archive size limit.");
                    }

                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }
            }
        }

        if (output.Length > CatalogContentArchiveLimits.MaximumArchiveBytes)
        {
            throw new InvalidOperationException("The completed export archive exceeds the size limit.");
        }
    }

    private static List<(string Key, string? ContentType)> GetLocalMedia(CatalogContentDocument document)
    {
        var result = new List<(string Key, string? ContentType)>();
        var names = new HashSet<string>(StringComparer.Ordinal) { "catalog.json" };
        foreach (var record in document.PluginMedia)
        {
            if (!record.Fields.TryGetValue("storage_key", out var value)
                || value.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            if (value.ValueKind != JsonValueKind.String)
            {
                throw new InvalidOperationException("Invalid media storage key in database snapshot.");
            }

            var key = value.GetString()!;
            if (!names.Add(CreateEntryName(key)))
            {
                throw new InvalidOperationException("Duplicate local media key in database snapshot.");
            }

            string? contentType = null;
            if (record.Fields.TryGetValue("content_type", out var contentTypeField)
                && contentTypeField.ValueKind == JsonValueKind.String)
            {
                contentType = contentTypeField.GetString();
            }

            result.Add((key, contentType));
        }

        return result;
    }

    private static string CreateEntryName(string key)
    {
        if (string.IsNullOrWhiteSpace(key)
            || key.StartsWith('/')
            || key.Contains('\\')
            || key.Contains(':')
            || key.Any(char.IsControl)
            || key.Split('/').Any(segment => string.IsNullOrWhiteSpace(segment) || segment is "." or ".."))
        {
            throw new InvalidOperationException("Unsafe media storage key in catalog export.");
        }

        return "media/" + key;
    }
}
