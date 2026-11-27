using RustServer.PluginCatalog.Api.Features.PluginCatalog.Media.Commands;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Media.Queries;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Organization.Commands;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Commands;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Queries;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Sites.Commands;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Sources.Commands;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Sources.Queries;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Commands;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Export;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Wipe;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.Codefling;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.Umod;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.RustHq;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.RogueDepot;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.LoneDesign;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.OnlyPlugins;
using System.Text.Json.Serialization;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Bulk;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.Bulk;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog;

public static class PluginCatalogFeatureRegistration
{
    public static IServiceCollection AddPluginCatalogFeature(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));

        services.AddScoped<SiteHandler>();
        services.AddScoped<OrganizationHandler>();
        services.AddScoped<CreatePluginHandler>();
        services.AddScoped<UpdatePluginHandler>();
        services.AddScoped<DeletePluginHandler>();
        services.AddScoped<GetPluginDetailsHandler>();
        services.AddScoped<ListPluginsHandler>();
        services.AddScoped<ResolvePluginsHandler>();
        services.AddScoped<CreateSourceHandler>();
        services.AddScoped<UpdateSourceHandler>();
        services.AddScoped<DeleteSourceHandler>();
        services.AddScoped<GetSourcesHandler>();
        services.AddScoped<UploadPluginMediaHandler>();
        services.AddScoped<CreateExternalPluginMediaHandler>();
        services.AddScoped<UpdatePluginMediaHandler>();
        services.AddScoped<DeletePluginMediaHandler>();
        services.AddScoped<SetPluginIconHandler>();
        services.AddScoped<GetPluginMediaHandler>();
        services.AddScoped<GetPluginMediaContentHandler>();
        services.AddScoped<ExportCatalogHandler>();
        services.AddScoped<CatalogImportOrchestrator>();
        services.AddScoped<RestorePreviewHandler>();
        services.AddScoped<RestoreCommitHandler>();
        services.AddScoped<WipeCatalogHandler>();
        services.AddScoped<IVersionProviderFactory, VersionProviderFactory>();
        services.AddCodeflingVersionProvider();
        services.AddUmodVersionProvider();
        services.AddRustHqVersionProvider();
        services.AddRogueDepotVersionProvider();
        services.AddLoneDesignVersionProvider();
        services.AddOnlyPluginsVersionProvider();
        services.AddScoped<RefreshPluginVersionHandler>();
        services.AddScoped<RefreshCatalogPlanHandler>();
        services.AddScoped<RefreshCatalogHandler>();
        services.AddHttpClient<IBulkVersionLookup, CatalogBulkVersionLookup>(client =>
            client.Timeout = TimeSpan.FromSeconds(120));

        return services;
    }
}
