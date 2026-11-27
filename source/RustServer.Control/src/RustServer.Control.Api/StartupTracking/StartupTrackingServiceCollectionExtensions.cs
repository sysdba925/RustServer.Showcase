using RustServer.Control.Application.StartupTracking;
using RustServer.Control.Infrastructure.StartupTracking;

namespace RustServer.Control.Api.StartupTracking;

public static class StartupTrackingServiceCollectionExtensions
{
    public static IServiceCollection AddStartupTrackingServices(this IServiceCollection services)
    {
        services.AddSingleton<IStartupLogSource, DockerComposeStartupLogSource>();
        services.AddSingleton<IStartupTrackingService, StartupTrackingService>();

        return services;
    }
}
