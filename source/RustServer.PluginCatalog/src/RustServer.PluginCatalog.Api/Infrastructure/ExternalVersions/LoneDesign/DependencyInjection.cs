using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.LoneDesign;

public static class DependencyInjection
{
    public static IServiceCollection AddLoneDesignVersionProvider(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<LoneDesignVersionOptions>()
            .BindConfiguration(LoneDesignVersionOptions.SectionName)
            .Validate(LoneDesignVersionOptions.IsValid, "Invalid ExternalVersions:LoneDesign configuration.")
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);

        services.AddHttpClient("LoneDesignVersionFeed", (serviceProvider, client) =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<LoneDesignVersionOptions>>().Value;
            client.BaseAddress = new Uri(options.ApiBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false
        });

        // The provider is singleton so the feed and refresh gate are shared across all requests.
        services.AddSingleton<LoneDesignVersionProvider>();
        services.AddSingleton<IVersionProvider>(serviceProvider =>
            serviceProvider.GetRequiredService<LoneDesignVersionProvider>());

        return services;
    }
}
