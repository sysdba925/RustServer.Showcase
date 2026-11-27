using RustServer.Control.Application.NetworkAccess;
using RustServer.Control.Application.Servers;
using RustServer.Control.Application.StartupTracking;

namespace RustServer.Control.Api.NetworkAccess;

/// <summary>
/// Re-applies persisted rules when Control starts and periodically afterwards. This closes the
/// startup race where Docker has started but the Rust container has not yet received its address,
/// and refreshes the maintenance DNAT after Docker assigns a new container address.
/// </summary>
public sealed class NetworkAccessReconciliationService(
    NetworkAccessOrchestrator orchestrator,
    IServerControl serverControl,
    IStartupTrackingService startupTracking,
    ILogger<NetworkAccessReconciliationService> logger) : BackgroundService
{
    private static readonly TimeSpan ReconciliationInterval = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(ReconciliationInterval);
        do
        {
            await ReconcileOnceAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task ReconcileOnceAsync(CancellationToken cancellationToken)
    {
        var ready = await IsRustReadyAsync(cancellationToken);
        try
        {
            await orchestrator.ReconcileAsync(ready, cancellationToken);
        }
        catch (Exception exception) when (exception is NetworkAccessSettingsStoreException or NetworkAccessRuleApplicationException)
        {
            logger.LogWarning(
                exception,
                "NetworkAccess reconciliation did not apply the persisted rules; it will retry in {RetryInterval}.",
                ReconciliationInterval);
        }
    }

    private async Task<bool> IsRustReadyAsync(CancellationToken cancellationToken)
    {
        try
        {
            var status = await serverControl.GetStatusAsync(cancellationToken);
            if (!status.IsReady)
            {
                return false;
            }

            return (await startupTracking.GetSnapshotAsync(cancellationToken)).Started;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogDebug(exception, "Rust readiness is unavailable; retaining the public port guard.");
            return false;
        }
    }
}
