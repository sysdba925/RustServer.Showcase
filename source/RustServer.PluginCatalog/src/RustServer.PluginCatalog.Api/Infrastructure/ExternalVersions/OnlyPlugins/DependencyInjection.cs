using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.OnlyPlugins;

public static class DependencyInjection
{
    public static IServiceCollection AddOnlyPluginsVersionProvider(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<OnlyPluginsVersionOptions>()
            .BindConfiguration(OnlyPluginsVersionOptions.SectionName)
            .Validate(OnlyPluginsVersionOptions.IsValid, "Invalid ExternalVersions:OnlyPlugins configuration.")
            .ValidateOnStart();

        services.AddHttpClient<OnlyPluginsVersionProvider>((serviceProvider, client) =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<OnlyPluginsVersionOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false
        });

        services.AddScoped<IVersionProvider>(serviceProvider =>
            serviceProvider.GetRequiredService<OnlyPluginsVersionProvider>());

        return services;
    }
}
