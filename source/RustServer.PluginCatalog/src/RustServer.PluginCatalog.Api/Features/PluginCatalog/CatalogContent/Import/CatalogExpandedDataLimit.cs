using System;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;

internal sealed class CatalogExpandedDataLimit
{
    private long _readBytes;

    public void Add(int bytes)
    {
        if (bytes > CatalogContentArchiveLimits.MaximumArchiveExpandedBytes - _readBytes)
        {
            throw new CatalogContentInputException(
                CatalogContentInputFailureKind.TooLarge,
                "The ZIP archive exceeds the expanded data limit.");
        }

        _readBytes += bytes;
    }
}
