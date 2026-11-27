using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.Codefling;

public static class DependencyInjection
{
    public static IServiceCollection AddCodeflingVersionProvider(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<CodeflingVersionOptions>()
            .BindConfiguration(CodeflingVersionOptions.SectionName)
            .Validate(CodeflingVersionOptions.IsValid, "Invalid ExternalVersions:Codefling configuration.")
            .ValidateOnStart();

        services.AddHttpClient<CodeflingVersionProvider>((serviceProvider, client) =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<CodeflingVersionOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false
        });

        services.AddScoped<IVersionProvider>(serviceProvider =>
            serviceProvider.GetRequiredService<CodeflingVersionProvider>());

        return services;
    }
}
