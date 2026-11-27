using RustServer.Control.Application.NetworkAccess;
using RustServer.Control.Infrastructure.NetworkAccess;

namespace RustServer.Control.Api.NetworkAccess;

public static class NetworkAccessServiceCollectionExtensions
{
    public static IServiceCollection AddNetworkAccessServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton(configuration
            .GetSection(NetworkAccessOptions.SectionName)
            .Get<NetworkAccessOptions>() ?? new NetworkAccessOptions());
        services.AddSingleton<INetworkAccessSettingsStore, FileNetworkAccessSettingsStore>();
        services.AddSingleton<INetworkAccessRuleApplier, UnixSocketNetworkAccessRuleApplier>();
        services.AddSingleton<NetworkAccessOrchestrator>();
        services.AddSingleton<GetNetworkAccessQueryHandler>();
        services.AddSingleton<UpdateNetworkAccessCommandHandler>();
        services.AddHostedService<NetworkAccessReconciliationService>();

        return services;
    }
}
