using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Application.ManualUpdate;

/// <summary>Stage prerequisites and snapshot consistency, independent of UI navigation.</summary>
internal static class ManualUpdateWorkflowGuards
{
    public static void EnsureSnapshot(ManualUpdateWorkflowSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (snapshot.WorkflowId == Guid.Empty ||
            snapshot.OperationHistory.Any(operation =>
                operation.WorkflowId != snapshot.WorkflowId || operation.OperationId == Guid.Empty) ||
            snapshot.OperationHistory.Select(operation => operation.OperationId).Distinct().Count() !=
            snapshot.OperationHistory.Count ||
            snapshot.OperationHistory.Count(operation =>
                operation.Status is ManualUpdateOperationStatus.Queued or ManualUpdateOperationStatus.Running) > 1)
        {
            throw new ManualUpdateTransitionException("Manual Update snapshot has inconsistent operation identities.");
        }

        if (!Enum.IsDefined(snapshot.CurrentStage) ||
            snapshot.CompletedStages.Distinct().Count() != snapshot.CompletedStages.Count ||
            snapshot.CompletedStages.Any(stage => !Enum.IsDefined(stage)))
        {
            throw new ManualUpdateTransitionException("Manual Update snapshot has invalid stages.");
        }
    }

    /// <summary>Shared operation exclusivity and retry gates; states own stage rules.</summary>
    public static void EnsureCanQueue(ManualUpdateWorkflowSnapshot snapshot, bool retry)
    {
        EnsureSnapshot(snapshot);

        if (snapshot.Status == ManualUpdateWorkflowStatus.Completed)
        {
            throw new ManualUpdateTransitionException("The Manual Update workflow is complete.");
        }

        if (snapshot.OperationHistory.Any(operation =>
            operation.Status is ManualUpdateOperationStatus.Queued or ManualUpdateOperationStatus.Running))
        {
            throw new ManualUpdateTransitionException("Another Manual Update operation is already active.");
        }

        if (!retry && snapshot.OperationHistory.LastOrDefault()?.Status is
            ManualUpdateOperationStatus.Failed or ManualUpdateOperationStatus.Interrupted)
        {
            throw new ManualUpdateTransitionException("Resolve the failed operation before another command.");
        }
    }

    public static void RequireText(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ManualUpdateTransitionException("Completed operation result must contain verified values.");
        }
    }

    public static void ValidateDraft(ManualUpdateDraftArtifact draft)
    {
        if (string.IsNullOrWhiteSpace(draft.Reference) ||
            string.IsNullOrWhiteSpace(draft.Sha256) ||
            draft.Sha256.Length != 64 ||
            !draft.Sha256.All(char.IsAsciiHexDigit) ||
            draft.SizeBytes <= 0)
        {
            throw new ManualUpdateTransitionException("Draft must have a reference, valid SHA-256 and positive size.");
        }
    }

    public static void RequireCompleted(IReadOnlyList<ManualUpdateStage> completed, ManualUpdateStage stage)
    {
        if (!completed.Contains(stage))
        {
            throw new ManualUpdateTransitionException($"Stage '{stage}' must complete first.");
        }
    }
}
