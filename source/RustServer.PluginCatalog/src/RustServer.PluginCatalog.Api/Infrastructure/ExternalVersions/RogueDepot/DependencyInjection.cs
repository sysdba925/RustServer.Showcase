using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.RogueDepot;

public static class DependencyInjection
{
    public static IServiceCollection AddRogueDepotVersionProvider(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<RogueDepotVersionOptions>()
            .BindConfiguration(RogueDepotVersionOptions.SectionName)
            .Validate(RogueDepotVersionOptions.IsValid, "Invalid ExternalVersions:RogueDepot configuration.")
            .ValidateOnStart();

        services.AddHttpClient<RogueDepotListingClient>((serviceProvider, client) =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<RogueDepotVersionOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false
        });

        services.AddScoped<RogueDepotVersionProvider>();
        services.AddScoped<IVersionProvider>(serviceProvider =>
            serviceProvider.GetRequiredService<RogueDepotVersionProvider>());

        return services;
    }
}
