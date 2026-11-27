using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Application.ManualUpdate.States;

public sealed class OxideState : IManualUpdateState
{
    public ManualUpdateStage Stage => ManualUpdateStage.Oxide;
    public ManualUpdateOperationType OperationType => ManualUpdateOperationType.ApplyOxide;
    public IManualUpdateState NextState => new CreateReleaseState();

    public void ValidatePrerequisites(ManualUpdateWorkflowSnapshot snapshot)
    {
        ManualUpdateWorkflowGuards.RequireCompleted(snapshot.CompletedStages, ManualUpdateStage.ApplyRust);
        if (snapshot.CompletedStages.Contains(Stage))
        {
            throw new ManualUpdateTransitionException("Oxide is already applied for this workflow.");
        }
    }

    public ManualUpdateWorkflowSnapshot ApplySuccessfulResult(
        ManualUpdateWorkflowSnapshot snapshot,
        ManualUpdateOperationSnapshot operation,
        ManualUpdateOperationResult result)
    {
        if (result is not ApplyOxideResult applied)
        {
            throw new ManualUpdateTransitionException("Operation result does not match the command.");
        }

        ManualUpdateWorkflowGuards.RequireText(applied.OxideVersionId);
        if (!string.Equals(operation.SelectedOxideVersionId, applied.OxideVersionId, StringComparison.Ordinal))
        {
            throw new ManualUpdateTransitionException("Applied Oxide version differs from the selected version.");
        }

        ArgumentNullException.ThrowIfNull(applied.OxideDraft);
        ManualUpdateWorkflowGuards.ValidateDraft(applied.OxideDraft);

        return snapshot with
        {
            OxideVersionId = applied.OxideVersionId,
            Drafts = snapshot.Drafts with { Oxide = applied.OxideDraft },
            StageResults = snapshot.StageResults with { ApplyOxide = applied }
        };
    }
}
