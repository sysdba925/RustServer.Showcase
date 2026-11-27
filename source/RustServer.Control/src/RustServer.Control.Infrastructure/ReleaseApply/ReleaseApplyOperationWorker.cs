using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RustServer.Control.Application.Operations;
using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Domain.Operations;
using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Infrastructure.ReleaseApply;

/// <summary>Processes durable Release Apply tasks through the existing mutation-locked orchestrator.</summary>
public sealed class ReleaseApplyOperationWorker : BackgroundService
{
    private readonly IReleaseApplyTaskStore _tasks;
    private readonly IReleaseApplyTaskQueue _queue;
    private readonly IOperationStore _operations;
    private readonly ReleaseApplyOrchestrator _orchestrator;
    private readonly TimeProvider _clock;
    private readonly ILogger<ReleaseApplyOperationWorker> _logger;
    private readonly ReleaseApplyExecutionGate _gate;

    public ReleaseApplyOperationWorker(
        IReleaseApplyTaskStore tasks,
        IReleaseApplyTaskQueue queue,
        IOperationStore operations,
        ReleaseApplyOrchestrator orchestrator,
        TimeProvider clock,
        ILogger<ReleaseApplyOperationWorker> logger,
        ReleaseApplyExecutionGate gate)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(gate);

        _tasks = tasks;
        _queue = queue;
        _operations = operations;
        _orchestrator = orchestrator;
        _clock = clock;
        _logger = logger;
        _gate = gate;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _gate.EnterAsync(stoppingToken);

        try
        {
            RecoverPersistedOperations();
        }
        finally
        {
            _gate.Exit();
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            Guid operationId;

            try
            {
                operationId = await _queue.DequeueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            await _gate.EnterAsync(stoppingToken);

            try
            {
                // Re-read after acquiring the gate: Reset Release may have
                // invalidated this queued operation while it was waiting.
                var task = _tasks.Get(operationId);

                if (task is null || task.Status != OperationStatus.Pending)
                {
                    continue;
                }

                await ExecuteTaskAsync(task, stoppingToken);
            }
            finally
            {
                _gate.Exit();
            }
        }
    }

    private void RecoverPersistedOperations()
    {
        // Pending operations may be queued again; Running operations may have partially changed Runtime.
        foreach (var task in _tasks.All())
        {
            if (task.Status == OperationStatus.Pending)
            {
                RestoreSharedOperation(task);
                _queue.TryEnqueue(task.OperationId);
            }
            else if (task.Status == OperationStatus.Running)
            {
                Mark(task with
                {
                    Status = OperationStatus.Failed,
                    FinishedAt = _clock.GetUtcNow(),
                    Error = $"Release Apply operation '{task.OperationId}' for attempt " +
                        $"'{task.AttemptId}' was interrupted. Use Reset Release to start a fresh attempt."
                });
            }
            else
            {
                RestoreSharedOperation(task);
            }
        }
    }

    private async Task ExecuteTaskAsync(ReleaseApplyTask task, CancellationToken stoppingToken)
    {
        Mark(task with
        {
            Status = OperationStatus.Running,
            StartedAt = _clock.GetUtcNow()
        });

        try
        {
            await SelectOrValidateAttemptAsync(task, stoppingToken);

            ReleaseApplySession snapshot;

            if (task.Mode == ReleaseApplyMode.Normal)
            {
                snapshot = await _orchestrator.ApplyAllAsync(task.AttemptId, stoppingToken);
            }
            else
            {
                snapshot = await _orchestrator.AdvanceAsync(task.AttemptId, stoppingToken);
            }

            if (snapshot.Execution == ReleaseApplyExecution.Failed)
            {
                Mark(task with
                {
                    Status = OperationStatus.Failed,
                    FinishedAt = _clock.GetUtcNow(),
                    Error = snapshot.Error
                });
            }
            else
            {
                Mark(task with
                {
                    Status = OperationStatus.Succeeded,
                    FinishedAt = _clock.GetUtcNow()
                });
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            Mark(task with
            {
                Status = OperationStatus.Failed,
                FinishedAt = _clock.GetUtcNow(),
                Error = $"Release Apply operation '{task.OperationId}' for attempt " +
                    $"'{task.AttemptId}' was interrupted by service shutdown."
            });
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Release Apply operation {OperationId}, release {ReleaseId}, attempt {AttemptId} failed",
                task.OperationId,
                task.ReleaseId,
                task.AttemptId);

            Mark(task with
            {
                Status = OperationStatus.Failed,
                FinishedAt = _clock.GetUtcNow(),
                Error = $"Release Apply operation '{task.OperationId}' for " +
                    $"release '{task.ReleaseId}' failed: {exception.Message}"
            });
        }
    }

    private async Task SelectOrValidateAttemptAsync(
        ReleaseApplyTask task,
        CancellationToken cancellationToken)
    {
        if (task.SelectFirst)
        {
            await _orchestrator.SelectAsync(
                task.ReleaseId, task.ReplaceExisting, task.AttemptId, cancellationToken);

            return;
        }

        var current = await _orchestrator.GetStateAsync(cancellationToken);

        if (current is null ||
            current.Id != task.AttemptId ||
            !string.Equals(current.Release.ReleaseId, task.ReleaseId, StringComparison.Ordinal))
        {
            throw new ReleaseApplyTransitionException(
                $"Operation '{task.OperationId}' expects release '{task.ReleaseId}' " +
                $"in attempt '{task.AttemptId}', but the persisted session is different.");
        }
    }

    private void RestoreSharedOperation(ReleaseApplyTask task)
    {
        var operation = new Operation(
            task.OperationId,
            OperationType.ReleaseApply,
            task.Status,
            task.CreatedAt,
            task.StartedAt,
            task.FinishedAt,
            null,
            task.Error,
            ReleaseApplyAttemptId: task.AttemptId);

        _operations.Restore(operation);
    }

    private void Mark(ReleaseApplyTask task)
    {
        _tasks.Update(task);

        var existing = _operations.Get(task.OperationId);

        if (existing is null)
        {
            RestoreSharedOperation(task);
        }
        else
        {
            var updated = existing with
            {
                Status = task.Status,
                StartedAt = task.StartedAt,
                FinishedAt = task.FinishedAt,
                Error = task.Error,
                ReleaseApplyAttemptId = task.AttemptId
            };

            _operations.Update(updated);
        }
    }
}
