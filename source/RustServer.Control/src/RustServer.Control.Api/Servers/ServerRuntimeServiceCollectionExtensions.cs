using RustServer.Control.Application.Servers;
using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Api.Servers;

public static class ServerRuntimeServiceCollectionExtensions
{
    public static IServiceCollection AddServerRuntimeServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton(configuration
            .GetSection(RustServerControlOptions.SectionName)
            .Get<RustServerControlOptions>() ?? new RustServerControlOptions());
        services.AddSingleton<IServerMutationLock, ServerMutationLock>();
        services.AddSingleton<IServerControl, DockerComposeServerControl>();

        return services;
    }
}
