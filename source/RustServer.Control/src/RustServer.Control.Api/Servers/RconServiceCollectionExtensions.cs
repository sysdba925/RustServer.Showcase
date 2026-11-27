using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Api.Servers;

public static class RconServiceCollectionExtensions
{
    public static IServiceCollection AddRconServices(
        this IServiceCollection services,
        Uri grpcUrl,
        RustServerRconPort rconPort)
    {
        services.AddSingleton(rconPort);
        services.AddRconGrpcClient(grpcUrl);

        return services;
    }
}
