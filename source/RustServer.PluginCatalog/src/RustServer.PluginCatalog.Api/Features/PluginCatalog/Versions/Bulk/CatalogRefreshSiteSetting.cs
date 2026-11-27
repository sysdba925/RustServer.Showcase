using RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Commands;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Bulk;

public sealed record CatalogRefreshSiteSetting(string SiteKey, string Mode, int IntervalMs);
