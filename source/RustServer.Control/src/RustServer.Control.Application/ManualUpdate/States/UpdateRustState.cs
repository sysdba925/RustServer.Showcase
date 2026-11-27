using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Application.ManualUpdate.States;

public sealed class UpdateRustState : IManualUpdateState
{
    public ManualUpdateStage Stage => ManualUpdateStage.UpdateRust;
    public ManualUpdateOperationType OperationType => ManualUpdateOperationType.PrepareRust;
    public IManualUpdateState NextState => new ApplyRustState();

    public void ValidatePrerequisites(ManualUpdateWorkflowSnapshot snapshot)
    {
        ManualUpdateWorkflowGuards.RequireCompleted(snapshot.CompletedStages, ManualUpdateStage.Source);
        if (snapshot.CompletedStages.Contains(Stage) ||
            snapshot.SourceRelease is null ||
            string.IsNullOrWhiteSpace(snapshot.SourceRelease.CleanRustArchiveReference))
        {
            throw new ManualUpdateTransitionException("A validated clean source is required for PrepareRust.");
        }
    }

    public ManualUpdateWorkflowSnapshot ApplySuccessfulResult(
        ManualUpdateWorkflowSnapshot snapshot,
        ManualUpdateOperationSnapshot operation,
        ManualUpdateOperationResult result)
    {
        if (result is not PrepareRustResult prepared)
        {
            throw new ManualUpdateTransitionException("Operation result does not match the command.");
        }

        if (prepared.Mode != operation.PreparationMode)
        {
            throw new ManualUpdateTransitionException("Prepared Rust mode does not match the requested mode.");
        }

        ManualUpdateWorkflowGuards.RequireText(prepared.RustBuildId);
        if (prepared.Mode == ManualUpdatePreparationMode.KeepCurrent &&
            !string.Equals(prepared.RustBuildId, snapshot.SourceRelease?.RustBuildId, StringComparison.Ordinal))
        {
            throw new ManualUpdateTransitionException(
                "KeepCurrent must reuse the Rust build of the validated source release.");
        }

        ManualUpdateWorkflowGuards.RequireText(prepared.PreparedWorkspaceReference);
        ArgumentNullException.ThrowIfNull(prepared.RustDraft);
        ManualUpdateWorkflowGuards.ValidateDraft(prepared.RustDraft);

        return snapshot with
        {
            RustBuildId = prepared.RustBuildId,
            PreparedRustWorkspaceReference = prepared.PreparedWorkspaceReference,
            Drafts = snapshot.Drafts with { Rust = prepared.RustDraft },
            StageResults = snapshot.StageResults with { PrepareRust = prepared }
        };
    }
}
