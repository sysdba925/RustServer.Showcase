using RustServer.Control.Application.Servers;
using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Api.Servers;

public static class ServerConfigurationServiceCollectionExtensions
{
    public static IServiceCollection AddServerConfigurationServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton(configuration
            .GetSection(ServerConfigurationOptions.SectionName)
            .Get<ServerConfigurationOptions>() ?? new ServerConfigurationOptions());
        services.AddSingleton<IServerConfigurationStore, FileServerConfigurationStore>();

        return services;
    }
}
