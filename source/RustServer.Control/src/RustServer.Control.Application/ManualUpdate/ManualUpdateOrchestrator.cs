using RustServer.Control.Application.Operations;
using RustServer.Control.Domain.ManualUpdate;
using RustServer.Control.Domain.Operations;
using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Application.ManualUpdate;

/// <summary>
/// Coordinates durable Manual Update transitions and the shared mutation reservation.
/// Nothing is queued or accepted without a registered real execution port.
/// </summary>
public sealed class ManualUpdateOrchestrator
{
    private readonly IManualUpdateWorkflowStore _store;
    private readonly ManualUpdateWorkflowStateMachine _machine;
    private readonly IOperationStore _sharedOperations;
    private readonly IReadOnlyDictionary<ManualUpdateOperationType, IManualUpdateExecutionPort> _ports;
    private readonly TimeProvider _clock;

    public ManualUpdateOrchestrator(
        IManualUpdateWorkflowStore store,
        ManualUpdateWorkflowStateMachine machine,
        IOperationStore sharedOperations,
        IEnumerable<IManualUpdateExecutionPort> executionPorts,
        TimeProvider clock)
    {
        _store = store;
        _machine = machine;
        _sharedOperations = sharedOperations;
        _ports = executionPorts.ToDictionary(port => port.Type);
        _clock = clock;
    }

    public Task<ManualUpdateWorkflowSnapshot> ReadStateAsync(CancellationToken cancellationToken = default) =>
        _store.LoadAsync(cancellationToken);

    public Task<ManualUpdateWorkflowSnapshot> DiscardAsync(CancellationToken cancellationToken = default)
    {
        if (_sharedOperations.HasActiveServerMutation())
        {
            throw new ManualUpdateTransitionException("Another server mutation is active.");
        }

        return _store.DiscardAsync(cancellationToken);
    }

    public async Task<ManualUpdateWorkflowSnapshot> CompletePublishedAsync(
        Guid operationId, ReleasePackage release, CancellationToken cancellationToken = default)
    {
        var snapshot = await _store.CompletePublishedAsync(operationId, release, cancellationToken);
        _sharedOperations.Restore(FromManualOperation(snapshot.OperationHistory[^1]));
        return snapshot;
    }

    public Task<ManualUpdateOperationSnapshot?> FindOperationAsync(
        Guid operationId, CancellationToken cancellationToken = default) =>
        _store.FindOperationAsync(operationId, cancellationToken);

    public Task<ManualUpdateSubmission> SubmitAsync(
        ManualUpdateOperationType type,
        ManualUpdatePreparationMode? mode = null,
        string? oxideVersionId = null,
        CancellationToken cancellationToken = default) =>
        ScheduleAsync(type, (snapshot, id) => type switch
        {
            ManualUpdateOperationType.CheckSource => _machine.QueueCheckSource(snapshot, id),
            ManualUpdateOperationType.PrepareRust => _machine.QueuePrepareRust(
                snapshot, id, mode ??
                    throw new ManualUpdateTransitionException("PrepareRust mode is required.")),
            ManualUpdateOperationType.ApplyRust => _machine.QueueApplyRust(snapshot, id),
            ManualUpdateOperationType.ApplyOxide => _machine.QueueApplyOxide(
                snapshot, id, oxideVersionId ??
                    throw new ManualUpdateTransitionException("Oxide version is required.")),
            ManualUpdateOperationType.PublishRelease => _machine.QueuePublishRelease(snapshot, id),
            _ => throw new ManualUpdateTransitionException("Unknown Manual Update operation.")
        }, cancellationToken);

    /// <summary>
    /// Retry is an explicit new durable operation after reconciliation; the failed ID
    /// remains in history and is never re-executed.
    /// </summary>
    public async Task<ManualUpdateSubmission> RetryAsync(
        Guid failedOperationId, CancellationToken cancellationToken = default)
    {
        var previous = await _store.FindOperationAsync(failedOperationId, cancellationToken);
        if (previous is null)
        {
            return ManualUpdateSubmission.Conflict("The previous operation was not found.");
        }

        return await ScheduleAsync(
            previous.Type,
            (snapshot, id) => _machine.Retry(snapshot, failedOperationId, id),
            cancellationToken);
    }

    private async Task<ManualUpdateSubmission> ScheduleAsync(
        ManualUpdateOperationType type,
        Func<ManualUpdateWorkflowSnapshot, Guid, ManualUpdateWorkflowSnapshot> transition,
        CancellationToken cancellationToken)
    {
        if (!_ports.TryGetValue(type, out var port))
        {
            return ManualUpdateSubmission.NotImplemented();
        }

        var shared = _sharedOperations.TryCreateServerMutation(ToSharedType(type));
        if (shared is null)
        {
            return ManualUpdateSubmission.Conflict("Another server mutation is active.");
        }

        ManualUpdateWorkflowSnapshot persisted;
        try
        {
            persisted = await _store.ChangeAsync(snapshot =>
            {
                var queued = transition(snapshot, shared.Id);
                var history = queued.OperationHistory.ToArray();
                history[^1] = history[^1] with { CreatedAt = shared.CreatedAt };
                return queued with { OperationHistory = history };
            }, cancellationToken);
        }
        catch (ManualUpdateTransitionException exception)
        {
            ReleaseReservation(shared, exception.Message);
            return ManualUpdateSubmission.Conflict(exception.Message);
        }
        catch
        {
            ReleaseReservation(shared, "Manual Update operation could not be persisted.");
            throw;
        }

        // Commit is durable before the real execution port sees the ID.
        // Failed dispatch cannot produce an Accepted response.
        if (!port.TryDispatch(shared.Id))
        {
            var error = new ManualUpdateError(
                "DispatchUnavailable", "No execution path accepted the persisted Manual Update operation.");
            try
            {
                await _store.ChangeAsync(snapshot =>
                {
                    var failed = _machine.FailOperation(snapshot, shared.Id, error, false);
                    return StampTransition(snapshot, failed);
                }, CancellationToken.None);
            }
            finally
            {
                ReleaseReservation(shared, error.Message);
            }

            return ManualUpdateSubmission.NotImplemented();
        }

        return ManualUpdateSubmission.Accepted(shared.Id, persisted.WorkflowId);
    }

    public async Task RecoverAfterRestartAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = await _store.ChangeAsync(snapshot =>
        {
            var recovered = _machine.RecoverAfterRestart(snapshot);
            return StampTransition(snapshot, recovered);
        }, cancellationToken);
        foreach (var operation in snapshot.OperationHistory)
        {
            var mapped = FromManualOperation(operation);
            _sharedOperations.Restore(mapped);
        }
    }

    /// <summary>Future workers persist each transition before reporting it to clients.</summary>
    public Task<ManualUpdateWorkflowSnapshot> StartAsync(
        Guid id, CancellationToken cancellationToken = default) =>
        ChangeOperationAsync(id, snapshot => _machine.StartOperation(snapshot, id), cancellationToken);

    public Task<ManualUpdateWorkflowSnapshot> AdvanceAsync(
        Guid id, CheckSourceStep step, string description, int? progress = null,
        CancellationToken cancellationToken = default) =>
        ChangeOperationAsync(id, snapshot => _machine.AdvanceOperation(
            snapshot, id, step, description, progress), cancellationToken);

    public Task<ManualUpdateWorkflowSnapshot> AdvanceAsync(
        Guid id, PrepareRustStep step, string description, int? progress = null,
        CancellationToken cancellationToken = default) =>
        ChangeOperationAsync(id, snapshot => _machine.AdvanceOperation(
            snapshot, id, step, description, progress), cancellationToken);

    public Task<ManualUpdateWorkflowSnapshot> AdvanceAsync(
        Guid id, ApplyRustStep step, string description, int? progress = null,
        CancellationToken cancellationToken = default) =>
        ChangeOperationAsync(id, snapshot => _machine.AdvanceOperation(
            snapshot, id, step, description, progress), cancellationToken);

    public Task<ManualUpdateWorkflowSnapshot> AdvanceAsync(
        Guid id, ApplyOxideStep step, string description, int? progress = null,
        CancellationToken cancellationToken = default) =>
        ChangeOperationAsync(id, snapshot => _machine.AdvanceOperation(
            snapshot, id, step, description, progress), cancellationToken);

    public Task<ManualUpdateWorkflowSnapshot> AdvanceAsync(
        Guid id, PublishReleaseStep step, string description, int? progress = null,
        CancellationToken cancellationToken = default) =>
        ChangeOperationAsync(id, snapshot => _machine.AdvanceOperation(
            snapshot, id, step, description, progress), cancellationToken);

    public Task<ManualUpdateWorkflowSnapshot> ReportProgressAsync(
        Guid id, string description, int? progress, CancellationToken cancellationToken = default) =>
        ChangeOperationAsync(id, snapshot => _machine.ReportOperationProgress(
            snapshot, id, description, progress), cancellationToken);

    public Task<ManualUpdateWorkflowSnapshot> AppendLogAsync(
        Guid id, string line, CancellationToken cancellationToken = default) =>
        ChangeOperationAsync(id, snapshot => _machine.AppendOperationLog(snapshot, id, line), cancellationToken);

    public Task<ManualUpdateWorkflowSnapshot> CompleteAsync(
        Guid id, ManualUpdateOperationResult result, CancellationToken cancellationToken = default) =>
        ChangeOperationAsync(id, snapshot => _machine.CompleteOperation(
            snapshot, id, result), cancellationToken);

    public Task<ManualUpdateWorkflowSnapshot> FailAsync(
        Guid id, ManualUpdateError error, bool requiresReconciliation,
        CancellationToken cancellationToken = default) =>
        ChangeOperationAsync(id, snapshot => _machine.FailOperation(
            snapshot, id, error, requiresReconciliation), cancellationToken);

    public Task<ManualUpdateWorkflowSnapshot> ConfirmSafeToRetryAsync(
        Guid id, CancellationToken cancellationToken = default) =>
        ChangeOperationAsync(id, snapshot => _machine.ConfirmSafeToRetry(snapshot, id), cancellationToken);

    public Task<ManualUpdateWorkflowSnapshot> ConfirmCompletedAfterReconciliationAsync(
        Guid id, ManualUpdateOperationResult result, CancellationToken cancellationToken = default) =>
        ChangeOperationAsync(id, snapshot => _machine.ConfirmCompletedAfterReconciliation(
            snapshot, id, result), cancellationToken);

    private async Task<ManualUpdateWorkflowSnapshot> ChangeOperationAsync(
        Guid id,
        Func<ManualUpdateWorkflowSnapshot, ManualUpdateWorkflowSnapshot> change,
        CancellationToken cancellationToken)
    {
        var snapshot = await _store.ChangeAsync(before =>
        {
            var after = change(before);
            return StampTransition(before, after);
        }, cancellationToken);
        var operation = snapshot.OperationHistory.Last();
        if (operation.OperationId != id)
        {
            throw new ManualUpdateTransitionException("A non-current operation was updated.");
        }

        _sharedOperations.Restore(FromManualOperation(operation));
        return snapshot;
    }

    private Operation FromManualOperation(ManualUpdateOperationSnapshot operation)
    {
        var status = operation.Status switch
        {
            ManualUpdateOperationStatus.Queued => OperationStatus.Pending,
            ManualUpdateOperationStatus.Running => OperationStatus.Running,
            ManualUpdateOperationStatus.Completed => OperationStatus.Succeeded,
            _ => OperationStatus.Failed
        };

        return new Operation(
            operation.OperationId, ToSharedType(operation.Type), status,
            operation.CreatedAt ?? DateTimeOffset.UnixEpoch,
            operation.StartedAt,
            operation.FinishedAt,
            null,
            operation.Error?.Message);
    }

    private ManualUpdateWorkflowSnapshot StampTransition(
        ManualUpdateWorkflowSnapshot before, ManualUpdateWorkflowSnapshot after)
    {
        if (before.OperationHistory.Count == 0 ||
            after.OperationHistory.Count == 0 ||
            before.OperationHistory[^1].OperationId != after.OperationHistory[^1].OperationId)
        {
            return after;
        }

        var previous = before.OperationHistory[^1];
        var current = after.OperationHistory[^1];
        if (previous.Status == current.Status)
        {
            return after;
        }

        var now = _clock.GetUtcNow();
        if (current.Status == ManualUpdateOperationStatus.Running)
        {
            current = current with { StartedAt = now };
        }

        if (current.Status is ManualUpdateOperationStatus.Completed
            or ManualUpdateOperationStatus.Failed
            or ManualUpdateOperationStatus.Interrupted)
        {
            current = current with { FinishedAt = now };
        }

        var history = after.OperationHistory.ToArray();
        history[^1] = current;
        return after with { OperationHistory = history };
    }

    private void ReleaseReservation(Operation shared, string error) =>
        _sharedOperations.Update(shared with
        {
            Status = OperationStatus.Failed,
            FinishedAt = _clock.GetUtcNow(),
            Error = error
        });

    private static OperationType ToSharedType(ManualUpdateOperationType type) => type switch
    {
        ManualUpdateOperationType.CheckSource => OperationType.ManualCheckSource,
        ManualUpdateOperationType.PrepareRust => OperationType.ManualPrepareRust,
        ManualUpdateOperationType.ApplyRust => OperationType.ManualApplyRust,
        ManualUpdateOperationType.ApplyOxide => OperationType.ManualApplyOxide,
        ManualUpdateOperationType.PublishRelease => OperationType.ManualPublishRelease,
        _ => throw new ManualUpdateTransitionException("Unknown Manual Update operation.")
    };
}
