using RustServer.Control.Application.Servers;
using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Api.Servers;

public static class ServerUpdateServiceCollectionExtensions
{
    public static IServiceCollection AddServerUpdateServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton(configuration
            .GetSection(RustServerUpdateOptions.SectionName)
            .Get<RustServerUpdateOptions>() ?? new RustServerUpdateOptions());
        services.AddSingleton(configuration
            .GetSection(OxideUpdateOptions.SectionName)
            .Get<OxideUpdateOptions>() ?? new OxideUpdateOptions());
        services.AddSingleton<IRustServerUpdater, RustServerUpdater>();
        services.AddSingleton<IOxideUpdater, OxideUpdater>();

        return services;
    }
}
