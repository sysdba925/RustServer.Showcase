using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Application.ManualUpdate;

/// <summary>
/// Compatibility facade for operation lifecycle, navigation and recovery.
/// Executable workflow decisions are delegated to the Context and concrete states.
/// </summary>
public sealed class ManualUpdateWorkflowStateMachine
{
    private readonly ManualUpdateOperationStateMachine _operations = new();

    public ManualUpdateWorkflowSnapshot Create(Guid workflowId)
    {
        if (workflowId == Guid.Empty)
        {
            throw new ManualUpdateTransitionException("Manual Update requires a nonempty workflow ID.");
        }

        return new ManualUpdateWorkflowSnapshot(
            workflowId, ManualUpdateWorkflowStatus.Idle, ManualUpdateStage.Source,
            [], null, null, null, null, new ManualUpdateDraftReferences(null, null),
            new ManualUpdateStageResults(null, null, null, null, null), [], null);
    }

    /// <summary>Browsing UI stages never changes prerequisites or completes a stage.</summary>
    public ManualUpdateWorkflowSnapshot SelectStage(
        ManualUpdateWorkflowSnapshot snapshot, ManualUpdateStage stage)
    {
        _ = new ManualUpdateContext(snapshot);
        if (!Enum.IsDefined(stage))
        {
            throw new ManualUpdateTransitionException("Unknown Manual Update stage.");
        }

        return snapshot with { CurrentStage = stage };
    }

    public ManualUpdateWorkflowSnapshot QueueCheckSource(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId) =>
        Queue(snapshot, operationId, ManualUpdateOperationType.CheckSource);

    public ManualUpdateWorkflowSnapshot QueuePrepareRust(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId, ManualUpdatePreparationMode mode) =>
        Queue(snapshot, operationId, ManualUpdateOperationType.PrepareRust, mode);

    public ManualUpdateWorkflowSnapshot QueueApplyRust(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId) =>
        Queue(snapshot, operationId, ManualUpdateOperationType.ApplyRust);

    /// <summary>
    /// The KeepCurrent path does not replace Rust Runtime files. A future verification
    /// adapter must independently establish the installed build before calling this.
    /// No operation is fabricated and this method is not exposed by the API.
    /// </summary>
    public ManualUpdateWorkflowSnapshot ConfirmVerifiedReusedRust(
        ManualUpdateWorkflowSnapshot snapshot, string verifiedRuntimeBuildId) =>
        new ManualUpdateContext(snapshot).ConfirmVerifiedReusedRust(verifiedRuntimeBuildId);

    public ManualUpdateWorkflowSnapshot QueueApplyOxide(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId, string oxideVersionId) =>
        Queue(snapshot, operationId, ManualUpdateOperationType.ApplyOxide, oxideVersionId: oxideVersionId);

    public ManualUpdateWorkflowSnapshot QueuePublishRelease(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId) =>
        Queue(snapshot, operationId, ManualUpdateOperationType.PublishRelease);

    public ManualUpdateWorkflowSnapshot StartOperation(ManualUpdateWorkflowSnapshot snapshot, Guid operationId) =>
        UpdateActive(snapshot, operationId, _operations.Start);

    public ManualUpdateWorkflowSnapshot AdvanceOperation(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId, CheckSourceStep step,
        string description, int? progress = null) =>
        UpdateActive(snapshot, operationId, operation => _operations.Advance(operation, step, description, progress));

    public ManualUpdateWorkflowSnapshot AdvanceOperation(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId, PrepareRustStep step,
        string description, int? progress = null) =>
        UpdateActive(snapshot, operationId, operation => _operations.Advance(operation, step, description, progress));

    public ManualUpdateWorkflowSnapshot AdvanceOperation(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId, ApplyRustStep step,
        string description, int? progress = null) =>
        UpdateActive(snapshot, operationId, operation => _operations.Advance(operation, step, description, progress));

    public ManualUpdateWorkflowSnapshot AdvanceOperation(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId, ApplyOxideStep step,
        string description, int? progress = null) =>
        UpdateActive(snapshot, operationId, operation => _operations.Advance(operation, step, description, progress));

    public ManualUpdateWorkflowSnapshot AdvanceOperation(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId, PublishReleaseStep step,
        string description, int? progress = null) =>
        UpdateActive(snapshot, operationId, operation => _operations.Advance(operation, step, description, progress));

    public ManualUpdateWorkflowSnapshot ReportOperationProgress(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId, string description, int? progress) =>
        UpdateActive(snapshot, operationId, operation => _operations.ReportProgress(operation, description, progress));

    public ManualUpdateWorkflowSnapshot AppendOperationLog(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId, string line) =>
        UpdateActive(snapshot, operationId, operation => _operations.AppendLog(operation, line));

    public ManualUpdateWorkflowSnapshot CompleteOperation(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId, ManualUpdateOperationResult result)
    {
        var operation = LastOperation(snapshot, operationId);
        RequireWorkflowActive(snapshot);
        var completed = _operations.Complete(operation, result);
        var updated = new ManualUpdateContext(snapshot).CompleteSuccessfulOperation(completed, result);

        return ReplaceLastOperation(updated, completed);
    }

    public ManualUpdateWorkflowSnapshot FailOperation(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId, ManualUpdateError error,
        bool requiresReconciliation)
    {
        var operation = LastOperation(snapshot, operationId);
        RequireWorkflowActive(snapshot);
        var failed = _operations.Fail(operation, error, requiresReconciliation);

        return ReplaceLastOperation(snapshot, failed) with
        {
            Status = ManualUpdateWorkflowStatus.Failed,
            LastError = error
        };
    }

    /// <summary>
    /// Called when restoring persisted state after restart. Never retries the interrupted work.
    /// This operation is idempotent on snapshots that have no active operation.
    /// </summary>
    public ManualUpdateWorkflowSnapshot RecoverAfterRestart(ManualUpdateWorkflowSnapshot snapshot)
    {
        ManualUpdateWorkflowGuards.EnsureSnapshot(snapshot);
        var active = snapshot.OperationHistory.Where(operation =>
            operation.Status is ManualUpdateOperationStatus.Queued or ManualUpdateOperationStatus.Running).ToArray();

        if (active.Length == 0)
        {
            if (snapshot.Status == ManualUpdateWorkflowStatus.RunningOperation)
            {
                throw new ManualUpdateTransitionException("Persisted workflow is running without an active operation.");
            }

            return snapshot;
        }

        if (snapshot.Status != ManualUpdateWorkflowStatus.RunningOperation ||
            snapshot.OperationHistory[^1].OperationId != active[0].OperationId)
        {
            throw new ManualUpdateTransitionException("Persisted active operation does not match workflow status.");
        }

        var interrupted = _operations.InterruptAfterRestart(active[0]);
        return ReplaceLastOperation(snapshot, interrupted) with
        {
            Status = ManualUpdateWorkflowStatus.Interrupted,
            LastError = interrupted.Error
        };
    }

    /// <summary>
    /// External reconciliation has confirmed that retrying will not duplicate side effects.
    /// The original operation remains Failed/Interrupted in history.
    /// </summary>
    public ManualUpdateWorkflowSnapshot ConfirmSafeToRetry(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId)
    {
        var operation = LastOperation(snapshot, operationId);
        var reconciled = _operations.ConfirmSafeToRetry(operation);

        return ReplaceLastOperation(snapshot, reconciled) with
        {
            Status = ManualUpdateWorkflowStatus.WaitingForOperator
        };
    }

    /// <summary>
    /// Reconciler supplies real, independently verified outcome after a failure/restart.
    /// Does not run commands and does not infer success from prior step progress.
    /// </summary>
    public ManualUpdateWorkflowSnapshot ConfirmCompletedAfterReconciliation(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId, ManualUpdateOperationResult verifiedResult)
    {
        var operation = LastOperation(snapshot, operationId);
        var completed = _operations.ConfirmCompletedAfterReconciliation(operation, verifiedResult);
        var updated = new ManualUpdateContext(snapshot).CompleteSuccessfulOperation(completed, verifiedResult);

        return ReplaceLastOperation(updated, completed);
    }

    /// <summary>A retry is an explicit new operation with a new identity, never a rerun of old history.</summary>
    public ManualUpdateWorkflowSnapshot Retry(
        ManualUpdateWorkflowSnapshot snapshot, Guid failedOperationId, Guid newOperationId)
    {
        var failed = LastOperation(snapshot, failedOperationId);
        if (failed.Status is not (ManualUpdateOperationStatus.Failed or ManualUpdateOperationStatus.Interrupted) ||
            failed.RequiresReconciliation)
        {
            throw new ManualUpdateTransitionException("Reconcile the failed operation before retrying.");
        }

        return Queue(snapshot, newOperationId, failed.Type, failed.PreparationMode,
            failed.SelectedOxideVersionId, retry: true);
    }

    /// <summary>
    /// Invalidation preserves history. No archived operation may appear active
    /// after its workflow has been replaced.
    /// </summary>
    public IReadOnlyList<ManualUpdateOperationSnapshot> ArchiveAfterSuccessfulReleaseApply(
        ManualUpdateWorkflowSnapshot snapshot)
    {
        ManualUpdateWorkflowGuards.EnsureSnapshot(snapshot);
        return snapshot.OperationHistory.Select(operation =>
        {
            if (operation.Status is not (
                ManualUpdateOperationStatus.Queued or ManualUpdateOperationStatus.Running))
            {
                return operation;
            }

            return operation with
            {
                Status = ManualUpdateOperationStatus.Interrupted,
                Description = "Workflow invalidated by successful Release Apply.",
                Error = new ManualUpdateError(
                    "WorkflowInvalidated", "The installed published Release was replaced or reapplied."),
                RequiresReconciliation = true
            };
        }).ToArray();
    }

    /// <summary>
    /// Explicit successful Release Apply resets unfinished Manual Update, even if its
    /// published pair is identical. Completed workflows remain historical results.
    /// </summary>
    public ManualUpdateWorkflowSnapshot InvalidateAfterSuccessfulReleaseApply(
        ManualUpdateWorkflowSnapshot snapshot, Guid newWorkflowId)
    {
        ManualUpdateWorkflowGuards.EnsureSnapshot(snapshot);
        if (snapshot.Status == ManualUpdateWorkflowStatus.Completed)
        {
            return snapshot;
        }

        if (newWorkflowId == snapshot.WorkflowId)
        {
            throw new ManualUpdateTransitionException("The reset workflow must have a new identity.");
        }

        return Create(newWorkflowId);
    }

    private ManualUpdateWorkflowSnapshot Queue(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId, ManualUpdateOperationType type,
        ManualUpdatePreparationMode? preparationMode = null, string? oxideVersionId = null, bool retry = false)
    {
        new ManualUpdateContext(snapshot).EnsureCanQueue(type, retry);

        if (snapshot.OperationHistory.Any(operation => operation.OperationId == operationId))
        {
            throw new ManualUpdateTransitionException("An operation ID cannot be reused.");
        }

        var operation = _operations.Queue(snapshot.WorkflowId, operationId, type, preparationMode, oxideVersionId);
        return snapshot with
        {
            Status = ManualUpdateWorkflowStatus.RunningOperation,
            OperationHistory = [.. snapshot.OperationHistory, operation],
            OxideVersionId = oxideVersionId ?? snapshot.OxideVersionId,
            LastError = null
        };
    }

    private ManualUpdateWorkflowSnapshot UpdateActive(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId,
        Func<ManualUpdateOperationSnapshot, ManualUpdateOperationSnapshot> transition)
    {
        var operation = LastOperation(snapshot, operationId);
        RequireWorkflowActive(snapshot);
        return ReplaceLastOperation(snapshot, transition(operation));
    }

    private static ManualUpdateOperationSnapshot LastOperation(
        ManualUpdateWorkflowSnapshot snapshot, Guid operationId)
    {
        ManualUpdateWorkflowGuards.EnsureSnapshot(snapshot);
        var operation = snapshot.OperationHistory.LastOrDefault();
        if (operation is null || operation.OperationId != operationId)
        {
            throw new ManualUpdateTransitionException("Only the current operation can transition.");
        }

        return operation;
    }

    private static ManualUpdateWorkflowSnapshot ReplaceLastOperation(
        ManualUpdateWorkflowSnapshot snapshot, ManualUpdateOperationSnapshot operation)
    {
        if (snapshot.OperationHistory.Count == 0 ||
            snapshot.OperationHistory[^1].OperationId != operation.OperationId ||
            operation.WorkflowId != snapshot.WorkflowId)
        {
            throw new ManualUpdateTransitionException("Operation identity does not match the workflow history.");
        }

        return snapshot with
        {
            OperationHistory = [.. snapshot.OperationHistory.Take(snapshot.OperationHistory.Count - 1), operation]
        };
    }

    private static void RequireWorkflowActive(ManualUpdateWorkflowSnapshot snapshot)
    {
        if (snapshot.Status != ManualUpdateWorkflowStatus.RunningOperation)
        {
            throw new ManualUpdateTransitionException("The workflow has no active operation.");
        }
    }
}
