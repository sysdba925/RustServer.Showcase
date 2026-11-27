using RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

internal sealed class CatalogContentPreviewInput
{
    public CatalogContentPreviewInput(
        CatalogContentDocument document,
        bool isZip,
        IReadOnlySet<string> archiveMediaStorageKeys,
        IReadOnlyDictionary<string, ValidatedPluginMediaContent> archiveMediaValidationResults,
        IReadOnlyDictionary<string, string> archiveMediaReadFailures,
        IReadOnlyDictionary<string, byte[]>? archiveOriginals = null)
    {
        Document = document ?? throw new ArgumentNullException(nameof(document));
        IsZip = isZip;
        ArchiveMediaStorageKeys = archiveMediaStorageKeys ?? throw new ArgumentNullException(nameof(archiveMediaStorageKeys));
        ArchiveMediaValidationResults = archiveMediaValidationResults ?? throw new ArgumentNullException(nameof(archiveMediaValidationResults));
        ArchiveMediaReadFailures = archiveMediaReadFailures ?? throw new ArgumentNullException(nameof(archiveMediaReadFailures));
        ArchiveOriginals = archiveOriginals ?? new Dictionary<string, byte[]>(StringComparer.Ordinal);
    }

    public CatalogContentDocument Document { get; }

    public bool IsZip { get; }

    public IReadOnlySet<string> ArchiveMediaStorageKeys { get; }

    public IReadOnlyDictionary<string, ValidatedPluginMediaContent> ArchiveMediaValidationResults { get; }

    public IReadOnlyDictionary<string, string> ArchiveMediaReadFailures { get; }

    // Retained only for Commit, bounded by the existing archive limits.
    public IReadOnlyDictionary<string, byte[]> ArchiveOriginals { get; }
}
