using RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Bulk;

public sealed record CatalogRefreshCandidate(Guid PluginId, string Name, string? CurrentKnownVersion, DateOnly LastCheckedDate, Guid? SourceId, string? SourceUrl, bool Supported, bool BulkSupported);
