using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.RustHq;

public static class DependencyInjection
{
    public static IServiceCollection AddRustHqVersionProvider(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<RustHqVersionOptions>()
            .BindConfiguration(RustHqVersionOptions.SectionName)
            .Validate(RustHqVersionOptions.IsValid, "Invalid ExternalVersions:RustHq configuration.")
            .ValidateOnStart();

        services.AddHttpClient<RustHqProductClient>((serviceProvider, client) =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<RustHqVersionOptions>>().Value;
            client.BaseAddress = new Uri(options.ManifestBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false
        });

        services.AddScoped<RustHqVersionProvider>();
        services.AddScoped<IVersionProvider>(serviceProvider =>
            serviceProvider.GetRequiredService<RustHqVersionProvider>());

        return services;
    }
}
