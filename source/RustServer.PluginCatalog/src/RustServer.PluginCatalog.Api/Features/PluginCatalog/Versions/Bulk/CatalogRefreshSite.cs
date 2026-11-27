using RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Bulk;

public sealed record CatalogRefreshSite(string SiteKey, bool SupportsBulk, IReadOnlyList<CatalogRefreshCandidate> Plugins);
