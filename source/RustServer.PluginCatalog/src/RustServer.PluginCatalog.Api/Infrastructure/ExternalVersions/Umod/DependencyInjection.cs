using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.Umod;

public static class DependencyInjection
{
    public static IServiceCollection AddUmodVersionProvider(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<UmodVersionOptions>()
            .BindConfiguration(UmodVersionOptions.SectionName)
            .Validate(UmodVersionOptions.IsValid, "Invalid ExternalVersions:Umod configuration.")
            .ValidateOnStart();

        services.AddHttpClient<UmodVersionProvider>((serviceProvider, client) =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<UmodVersionOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false
        });

        services.AddScoped<IVersionProvider>(serviceProvider =>
            serviceProvider.GetRequiredService<UmodVersionProvider>());

        return services;
    }
}
