using RustServer.Control.Application.Operations;
using RustServer.Control.Application.Wipe;
using RustServer.Control.Infrastructure.Operations;
using RustServer.Control.Infrastructure.Wipe;

namespace RustServer.Control.Api.Operations;

public static class OperationsServiceCollectionExtensions
{
    public static IServiceCollection AddOperationServices(this IServiceCollection services)
    {
        services.AddSingleton<IOperationStore, InMemoryOperationStore>();
        services.AddSingleton<IRustUpdateOperationQueue, InMemoryRustUpdateOperationQueue>();
        services.AddSingleton<IRustUpdateOperationService, RustUpdateOperationService>();
        services.AddSingleton<IOxideUpdateOperationQueue, InMemoryOxideUpdateOperationQueue>();
        services.AddSingleton<IOxideUpdateOperationService, OxideUpdateOperationService>();
        services.AddSingleton<IWipeOperationQueue, InMemoryWipeOperationQueue>();
        services.AddSingleton<IWipeEngine, WipeEngine>();
        services.AddSingleton<IWipeOperationService, WipeOperationService>();
        services.AddHostedService<RustUpdateOperationWorker>();
        services.AddHostedService<OxideUpdateOperationWorker>();
        services.AddHostedService<WipeOperationWorker>();

        return services;
    }
}
