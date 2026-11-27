using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Infrastructure.ManualUpdate;

/// <summary>
/// Runs only CheckSource. All transitions go through the existing orchestrator
/// and durable workflow; there is no second workflow engine or operation record.
/// </summary>
public sealed class CheckSourceExecutionWorker(
    CheckSourceExecutionQueue queue,
    ManualUpdateOrchestrator orchestrator,
    ICheckSourceInspector inspector,
    ILogger<CheckSourceExecutionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            Guid id;
            try
            {
                id = await queue.DequeueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            await RunAsync(id, stoppingToken);
        }
    }

    private async Task RunAsync(Guid id, CancellationToken stoppingToken)
    {
        var checkingArchive = false;
        try
        {
            var existing = await orchestrator.FindOperationAsync(id, stoppingToken);
            if (existing is not { Type: ManualUpdateOperationType.CheckSource,
                Status: ManualUpdateOperationStatus.Queued })
            {
                return;
            }

            await orchestrator.StartAsync(id, stoppingToken);
            await orchestrator.AdvanceAsync(id, CheckSourceStep.ValidatingAppliedRelease,
                "Validating the applied published Release and its manifest.", 10, stoppingToken);
            await orchestrator.AppendLogAsync(id,
                "Reading the installed Release Apply record and published manifest.", stoppingToken);

            var applied = await inspector.ValidateAppliedReleaseAsync(stoppingToken);

            await orchestrator.AppendLogAsync(id,
                $"Published Release '{applied.ReleaseId}', Rust Build ID '{applied.RustBuildId}' and archive metadata agree.",
                stoppingToken);
            await orchestrator.AdvanceAsync(id, CheckSourceStep.CheckingCleanArchive,
                "Checking the clean Rust archive contents and checksum.", 50, stoppingToken);
            checkingArchive = true;

            var archiveReference = await inspector.VerifyCleanRustArchiveAsync(applied, stoppingToken);

            await orchestrator.AppendLogAsync(id,
                $"Clean Rust archive '{applied.RustArchive.FileName}' verified against SHA-256 and checked as a usable ZIP.",
                stoppingToken);
            await orchestrator.ReportProgressAsync(id, "Clean Rust source archive verified.", 100, stoppingToken);
            await orchestrator.CompleteAsync(id, new CheckSourceResult(
                applied.ReleaseId, applied.RustBuildId, archiveReference), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Recovery marks the persisted Queued/Running operation Interrupted.
            // Do not retry automatically or fake a final result during shutdown.
            logger.LogInformation("CheckSource {OperationId} was interrupted by shutdown.", id);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "CheckSource operation {OperationId} failed.", id);
            var error = exception switch
            {
                CheckSourceException source => new ManualUpdateError(source.Code, source.Message),
                HttpRequestException network when network.StatusCode == System.Net.HttpStatusCode.NotFound =>
                    new ManualUpdateError(
                        checkingArchive ? "CleanArchiveUnavailable" : "PublishedReleaseUnavailable",
                        $"The applied published Release or its clean archive is missing in GitHub storage: {network.Message}"),
                HttpRequestException network => new ManualUpdateError(
                    "GitHubUnavailable", $"GitHub Release storage request failed: {network.Message}"),
                IOException io => new ManualUpdateError(
                    "CleanArchiveUnavailable", $"The clean Rust source could not be read: {io.Message}"),
                ArgumentException config => new ManualUpdateError(
                    "ConfigurationInvalid", $"Release Apply configuration is invalid: {config.Message}"),
                _ => new ManualUpdateError(
                    "CheckSourceFailed", "Source verification failed. Check the Control service logs.")
            };

            try
            {
                var current = await orchestrator.FindOperationAsync(id, CancellationToken.None);
                if (current is { Status: ManualUpdateOperationStatus.Running })
                {
                    await orchestrator.AppendLogAsync(id, $"CheckSource failed: {error.Code}: {error.Message}",
                        CancellationToken.None);
                }

                if (current is { Status: ManualUpdateOperationStatus.Running or ManualUpdateOperationStatus.Queued })
                {
                    await orchestrator.FailAsync(id, error, requiresReconciliation: false,
                        cancellationToken: CancellationToken.None);
                }
            }
            catch (Exception persistence)
            {
                // Preserve the previously durable state; startup recovery will mark
                // any unconfirmed operation Interrupted, rather than invent success.
                logger.LogError(persistence,
                    "Could not persist failure for CheckSource {OperationId}.", id);
            }
        }
    }
}
