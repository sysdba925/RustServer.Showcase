using RustServer.Control.Application.Operations;
using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Domain.Operations;

namespace RustServer.Control.Infrastructure.ReleaseApply;

/// <summary>
/// Resets Release Apply to the unselected state. The installed-release record, Runtime,
/// verified archive cache and historical task records remain untouched.
/// </summary>
public sealed class ReleaseApplyResetService
{
    private readonly ReleaseApplyExecutionGate _gate;
    private readonly ReleaseApplyOrchestrator _orchestrator;
    private readonly IReleaseApplyTaskStore _tasks;
    private readonly IOperationStore _operations;
    private readonly TimeProvider _clock;

    public ReleaseApplyResetService(
        ReleaseApplyExecutionGate gate,
        ReleaseApplyOrchestrator orchestrator,
        IReleaseApplyTaskStore tasks,
        IOperationStore operations,
        TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(clock);

        _gate = gate;
        _orchestrator = orchestrator;
        _tasks = tasks;
        _operations = operations;
        _clock = clock;
    }

    public async Task ResetAsync(CancellationToken cancellationToken = default)
    {
        if (!_gate.TryEnter())
        {
            throw new ReleaseApplyQueueConflictException(
                "Release Apply is currently executing. Reset is available after the running operation finishes.");
        }

        try
        {
            // Invalidate pending tasks before clearing the workflow snapshot.
            // A queued ID may remain in the in-memory channel, but the worker
            // checks its durable status again before executing it.
            foreach (var task in _tasks.All())
            {
                if (task.Status is OperationStatus.Pending or OperationStatus.Running)
                {
                    CancelTask(task);
                }
            }

            await _orchestrator.ResetAsync(cancellationToken);
        }
        finally
        {
            _gate.Exit();
        }
    }

    private void CancelTask(ReleaseApplyTask task)
    {
        var finishedAt = _clock.GetUtcNow();
        var reason = $"Release Apply operation '{task.OperationId}' for release " +
            $"'{task.ReleaseId}' and attempt '{task.AttemptId}' was cancelled by Reset Release.";

        var cancelled = task with
        {
            Status = OperationStatus.Failed,
            FinishedAt = finishedAt,
            Error = reason
        };

        _tasks.Update(cancelled);

        var operation = _operations.Get(task.OperationId);

        if (operation is null)
        {
            var restored = new Operation(
                task.OperationId,
                OperationType.ReleaseApply,
                OperationStatus.Failed,
                task.CreatedAt,
                task.StartedAt,
                finishedAt,
                null,
                reason,
                ReleaseApplyAttemptId: task.AttemptId);

            _operations.Restore(restored);
        }
        else
        {
            var updated = operation with
            {
                Status = OperationStatus.Failed,
                FinishedAt = finishedAt,
                Error = reason,
                ReleaseApplyAttemptId = task.AttemptId
            };

            _operations.Update(updated);
        }
    }
}
