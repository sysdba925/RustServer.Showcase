using RustServer.PluginCatalog.Api.Features.PluginCatalog.Media.Transport;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Organization.Transport;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Transport;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Sites.Transport;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Sources.Transport;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Transport;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Bulk;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Export;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Wipe;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog;

public static class PluginCatalogEndpoints
{
    public static IEndpointRouteBuilder MapPluginCatalogEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapSiteEndpoints();
        endpoints.MapOrganizationEndpoints();
        endpoints.MapPluginEndpoints();
        endpoints.MapSourceEndpoints();
        endpoints.MapVersionEndpoints();
        endpoints.MapCatalogRefreshEndpoints();
        endpoints.MapPluginMediaEndpoints();
        endpoints.MapCatalogExportEndpoints();
        endpoints.MapCatalogRestorePreviewEndpoints();
        endpoints.MapCatalogRestoreCommitEndpoints();
        endpoints.MapCatalogWipeEndpoints();
        return endpoints;
    }
}
