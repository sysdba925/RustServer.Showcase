using RustServer.Control.Application.Operations;
using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Domain.Operations;

namespace RustServer.Control.Infrastructure.ReleaseApply;

/// <summary>Persists and queues a Release Apply task without running filesystem work in the HTTP request.</summary>
public sealed class ReleaseApplyOperationService
{
    private readonly ReleaseApplyOptions _options;
    private readonly IReleaseApplyTaskStore _tasks;
    private readonly IReleaseApplyTaskQueue _queue;
    private readonly IOperationStore _operations;
    private readonly TimeProvider _clock;
    private readonly ReleaseApplyExecutionGate _gate;

    public ReleaseApplyOperationService(
        ReleaseApplyOptions options,
        IReleaseApplyTaskStore tasks,
        IReleaseApplyTaskQueue queue,
        IOperationStore operations,
        TimeProvider clock,
        ReleaseApplyExecutionGate gate)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(gate);

        _options = options;
        _tasks = tasks;
        _queue = queue;
        _operations = operations;
        _clock = clock;
        _gate = gate;
    }

    public ReleaseApplyTask Queue(
        string releaseId,
        ReleaseApplyMode mode,
        Guid? attemptId,
        bool replaceExisting)
    {
        _options.Validate();
        ArgumentException.ThrowIfNullOrWhiteSpace(releaseId);

        if (!_gate.TryEnter())
        {
            throw new ReleaseApplyQueueConflictException(
                $"Cannot queue release '{releaseId}' while Release Apply is executing or resetting.");
        }

        try
        {
            if (_tasks.HasActive())
            {
                throw new ReleaseApplyQueueConflictException(
                    $"Cannot queue release '{releaseId}': another Release Apply task is already active.");
            }

            var operation = _operations.TryCreateServerMutation(OperationType.ReleaseApply);

            if (operation is null)
            {
                throw new ReleaseApplyQueueConflictException(
                    $"Cannot queue release '{releaseId}': another server-mutating operation is active.");
            }

            var selectedAttemptId = attemptId ?? Guid.NewGuid();
            var task = new ReleaseApplyTask(
                operation.Id,
                selectedAttemptId,
                releaseId,
                mode,
                attemptId is null,
                replaceExisting,
                OperationStatus.Pending,
                _clock.GetUtcNow(),
                null,
                null,
                null);

            try
            {
                _tasks.Create(task);
                _operations.Update(operation with
                {
                    ReleaseApplyAttemptId = task.AttemptId
                });

                if (!_queue.TryEnqueue(operation.Id))
                {
                    throw new InvalidOperationException(
                        $"Execution queue rejected Release Apply operation '{operation.Id}' " +
                        $"for release '{releaseId}' and attempt '{task.AttemptId}'.");
                }

                return task;
            }
            catch (Exception exception)
            {
                var error = $"Failed to schedule Release Apply operation '{operation.Id}' " +
                    $"for release '{releaseId}' and attempt '{task.AttemptId}'.";

                _operations.Update(operation with
                {
                    Status = OperationStatus.Failed,
                    FinishedAt = _clock.GetUtcNow(),
                    Error = error
                });

                if (_tasks.Get(operation.Id) is not null)
                {
                    _tasks.Update(task with
                    {
                        Status = OperationStatus.Failed,
                        FinishedAt = _clock.GetUtcNow(),
                        Error = error
                    });
                }

                throw new InvalidOperationException(error, exception);
            }
        }
        finally
        {
            _gate.Exit();
        }
    }
}

public sealed class ReleaseApplyQueueConflictException : InvalidOperationException
{
    public ReleaseApplyQueueConflictException(string message)
        : base(message)
    {
    }
}
