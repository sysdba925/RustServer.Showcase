using RustServer.Control.Application.ManualUpdate.States;
using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Application.ManualUpdate;

/// <summary>
/// Conventional State Pattern context. The persisted snapshot is the sole source of truth.
/// CurrentState is reconstructed from completed workflow stages, never the UI's CurrentStage.
/// </summary>
public sealed class ManualUpdateContext
{
    public ManualUpdateContext(ManualUpdateWorkflowSnapshot snapshot)
    {
        ManualUpdateWorkflowGuards.EnsureSnapshot(snapshot);
        Snapshot = snapshot;
        CurrentState = new SourceState();

        // The ordered completed-stage prefix is already durable. Rebuild the concrete state
        // without executing any operation or persisting a CLR class name.
        foreach (var completed in snapshot.CompletedStages)
        {
            if (CurrentState.Stage != completed)
            {
                throw new ManualUpdateTransitionException(
                    "Persisted Manual Update stages do not form the permitted workflow sequence.");
            }

            if (CurrentState.NextState is not null)
            {
                TransitionToNextState();
            }
        }

        var published = snapshot.CompletedStages.Contains(ManualUpdateStage.CreateRelease);
        if ((snapshot.Status == ManualUpdateWorkflowStatus.Completed) != published)
        {
            throw new ManualUpdateTransitionException(
                "Persisted Manual Update completion does not match the terminal state.");
        }
    }

    public IManualUpdateState CurrentState { get; private set; }
    public ManualUpdateWorkflowSnapshot Snapshot { get; private set; }

    /// <summary>Transitions only to the current state's declared successor after completion.</summary>
    public void TransitionToNextState()
    {
        if (!Snapshot.CompletedStages.Contains(CurrentState.Stage) ||
            CurrentState.NextState is not { } next)
        {
            throw new ManualUpdateTransitionException(
                "Manual Update cannot transition before a successful stage or beyond publication.");
        }

        CurrentState = next;
    }

    public void EnsureCanQueue(ManualUpdateOperationType type, bool retry)
    {
        ManualUpdateWorkflowGuards.EnsureCanQueue(Snapshot, retry);

        if (CurrentState.OperationType != type)
        {
            throw new ManualUpdateTransitionException(
                $"Operation '{type}' is not permitted while awaiting '{CurrentState.Stage}'.");
        }

        CurrentState.ValidatePrerequisites(Snapshot);
    }

    /// <summary>
    /// Called after the operation machine has accepted a completed, validated operation.
    /// All state-specific result checks run before the workflow stage advances.
    /// </summary>
    public ManualUpdateWorkflowSnapshot CompleteSuccessfulOperation(
        ManualUpdateOperationSnapshot operation, ManualUpdateOperationResult result)
    {
        if (operation.WorkflowId != Snapshot.WorkflowId ||
            operation.Status != ManualUpdateOperationStatus.Completed ||
            CurrentState.OperationType != operation.Type)
        {
            throw new ManualUpdateTransitionException(
                "Completed operation does not match the current Manual Update state.");
        }

        var updated = CurrentState.ApplySuccessfulResult(Snapshot, operation, result);
        return CompleteStage(updated);
    }

    public ManualUpdateWorkflowSnapshot ConfirmVerifiedReusedRust(string verifiedRuntimeBuildId)
    {
        EnsureCanQueue(ManualUpdateOperationType.ApplyRust, retry: false);
        // This exceptional verification path deliberately records no synthetic file operation.
        var rustState = (ApplyRustState)CurrentState;
        return CompleteStage(rustState.ConfirmVerifiedReusedRust(Snapshot, verifiedRuntimeBuildId));
    }

    private ManualUpdateWorkflowSnapshot CompleteStage(ManualUpdateWorkflowSnapshot updated)
    {
        var stage = CurrentState.Stage;
        if (Snapshot.CompletedStages.Contains(stage))
        {
            throw new ManualUpdateTransitionException("An already completed stage cannot complete twice.");
        }

        Snapshot = updated with
        {
            CompletedStages = [.. Snapshot.CompletedStages, stage],
            Status = CurrentState.NextState is null
                ? ManualUpdateWorkflowStatus.Completed
                : ManualUpdateWorkflowStatus.WaitingForOperator,
            LastError = null
        };

        if (CurrentState.NextState is not null)
        {
            TransitionToNextState();
        }

        return Snapshot;
    }
}
