using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Application.ManualUpdate.States;

public sealed class ApplyRustState : IManualUpdateState
{
    public ManualUpdateStage Stage => ManualUpdateStage.ApplyRust;
    public ManualUpdateOperationType OperationType => ManualUpdateOperationType.ApplyRust;
    public IManualUpdateState NextState => new OxideState();

    public void ValidatePrerequisites(ManualUpdateWorkflowSnapshot snapshot)
    {
        ManualUpdateWorkflowGuards.RequireCompleted(snapshot.CompletedStages, ManualUpdateStage.UpdateRust);
        if (snapshot.CompletedStages.Contains(Stage) ||
            string.IsNullOrWhiteSpace(snapshot.PreparedRustWorkspaceReference) ||
            snapshot.Drafts.Rust is null)
        {
            throw new ManualUpdateTransitionException(
                "A prepared Rust workspace and draft are required for ApplyRust.");
        }
    }

    public ManualUpdateWorkflowSnapshot ApplySuccessfulResult(
        ManualUpdateWorkflowSnapshot snapshot,
        ManualUpdateOperationSnapshot operation,
        ManualUpdateOperationResult result)
    {
        if (result is not ApplyRustResult applied)
        {
            throw new ManualUpdateTransitionException("Operation result does not match the command.");
        }

        ManualUpdateWorkflowGuards.RequireText(applied.RustBuildId);
        if (!string.Equals(applied.RustBuildId, snapshot.RustBuildId, StringComparison.Ordinal))
        {
            throw new ManualUpdateTransitionException("Applied Rust build does not match the prepared build.");
        }

        return snapshot with { StageResults = snapshot.StageResults with { ApplyRust = applied } };
    }

    /// <summary>
    /// An independently verified KeepCurrent Runtime can be retained without any file-apply
    /// operation. This is intentionally not an HTTP command or a fabricated operation.
    /// </summary>
    public ManualUpdateWorkflowSnapshot ConfirmVerifiedReusedRust(
        ManualUpdateWorkflowSnapshot snapshot, string verifiedRuntimeBuildId)
    {
        if (snapshot.StageResults.PrepareRust?.Mode != ManualUpdatePreparationMode.KeepCurrent ||
            !string.Equals(snapshot.RustBuildId, verifiedRuntimeBuildId, StringComparison.Ordinal) ||
            !string.Equals(snapshot.SourceRelease?.RustBuildId, verifiedRuntimeBuildId, StringComparison.Ordinal))
        {
            throw new ManualUpdateTransitionException(
                "Only independently verified KeepCurrent Rust can skip Runtime replacement.");
        }

        return snapshot with
        {
            StageResults = snapshot.StageResults with
            {
                ApplyRust = new ApplyRustResult(verifiedRuntimeBuildId, ReusedExistingRuntime: true)
            }
        };
    }
}
