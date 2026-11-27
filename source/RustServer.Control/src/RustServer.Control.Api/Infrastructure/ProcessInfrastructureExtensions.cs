using RustServer.Control.Application.Processes;
using RustServer.Control.Infrastructure.Processes;

namespace RustServer.Control.Api.Infrastructure;

public static class ProcessInfrastructureExtensions
{
    public static IServiceCollection AddProcessInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<IProcessExecutor, SystemProcessExecutor>();
        services.AddSingleton(TimeProvider.System);

        return services;
    }
}
