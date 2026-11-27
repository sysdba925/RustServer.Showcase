namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

internal static class CatalogContentArchiveLimits
{
    internal const int MaximumArchiveBytes = 68 * 1024 * 1024;
    internal const int MaximumCatalogBytes = 4 * 1024 * 1024;
    internal const int MaximumArchiveEntries = 1_000;
    internal const int MaximumMediaEntryBytes = 10 * 1024 * 1024;
    internal const long MaximumArchiveExpandedBytes = 64L * 1024 * 1024;
    internal const int BufferSize = 80 * 1024;
}
