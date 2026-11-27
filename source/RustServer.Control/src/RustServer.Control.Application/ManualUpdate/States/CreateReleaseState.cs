using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Application.ManualUpdate.States;

/// <summary>The final state remains selected after successful publication; there is no successor.</summary>
public sealed class CreateReleaseState : IManualUpdateState
{
    public ManualUpdateStage Stage => ManualUpdateStage.CreateRelease;
    public ManualUpdateOperationType OperationType => ManualUpdateOperationType.PublishRelease;
    public IManualUpdateState? NextState => null;

    public void ValidatePrerequisites(ManualUpdateWorkflowSnapshot snapshot)
    {
        ManualUpdateWorkflowGuards.RequireCompleted(snapshot.CompletedStages, ManualUpdateStage.Oxide);
        if (snapshot.CompletedStages.Contains(Stage) ||
            snapshot.StageResults.PrepareRust is null ||
            snapshot.StageResults.ApplyRust is null ||
            snapshot.StageResults.ApplyOxide is null ||
            snapshot.Drafts.Rust is null ||
            snapshot.Drafts.Oxide is null)
        {
            throw new ManualUpdateTransitionException(
                "Publishing requires the prepared Rust/Oxide pair and both clean draft archives.");
        }

        ManualUpdateWorkflowGuards.ValidateDraft(snapshot.Drafts.Rust);
        ManualUpdateWorkflowGuards.ValidateDraft(snapshot.Drafts.Oxide);
    }

    public ManualUpdateWorkflowSnapshot ApplySuccessfulResult(
        ManualUpdateWorkflowSnapshot snapshot,
        ManualUpdateOperationSnapshot operation,
        ManualUpdateOperationResult result)
    {
        if (result is not PublishReleaseResult published)
        {
            throw new ManualUpdateTransitionException("Operation result does not match the command.");
        }

        ManualUpdateWorkflowGuards.RequireText(published.ReleaseId);
        return snapshot with { StageResults = snapshot.StageResults with { PublishRelease = published } };
    }
}
