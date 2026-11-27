using Microsoft.Extensions.Hosting;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Infrastructure.ManualUpdate;

/// <summary>
/// Recovers persisted unconfirmed work before the host begins accepting requests.
/// It never invokes execution ports or replays a Runtime mutation.
/// </summary>
public sealed class ManualUpdateRecoveryService(
    ManualUpdateOrchestrator orchestrator,
    ReleaseApplyOptions options) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.StateRoot))
        {
            // An unconfigured optional feature cannot prevent the core API starting.
            // GET management/state reports missing configuration explicitly.
            return Task.CompletedTask;
        }

        return orchestrator.RecoverAfterRestartAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
