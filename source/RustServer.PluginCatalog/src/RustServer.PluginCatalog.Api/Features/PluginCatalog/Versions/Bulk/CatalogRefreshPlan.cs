using RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Bulk;

public sealed record CatalogRefreshPlan(int TotalPlugins, IReadOnlyList<CatalogRefreshSite> Sites);
