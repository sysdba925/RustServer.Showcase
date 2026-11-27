using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Application.ManualUpdate.States;

public sealed class SourceState : IManualUpdateState
{
    public ManualUpdateStage Stage => ManualUpdateStage.Source;
    public ManualUpdateOperationType OperationType => ManualUpdateOperationType.CheckSource;
    public IManualUpdateState NextState => new UpdateRustState();

    public void ValidatePrerequisites(ManualUpdateWorkflowSnapshot snapshot)
    {
        if (snapshot.CompletedStages.Count != 0)
        {
            throw new ManualUpdateTransitionException(
                "A validated source cannot be replaced during an unfinished workflow.");
        }
    }

    public ManualUpdateWorkflowSnapshot ApplySuccessfulResult(
        ManualUpdateWorkflowSnapshot snapshot,
        ManualUpdateOperationSnapshot operation,
        ManualUpdateOperationResult result)
    {
        if (result is not CheckSourceResult source)
        {
            throw new ManualUpdateTransitionException("Operation result does not match the command.");
        }

        ManualUpdateWorkflowGuards.RequireText(source.AppliedReleaseId);
        ManualUpdateWorkflowGuards.RequireText(source.RustBuildId);
        ManualUpdateWorkflowGuards.RequireText(source.CleanRustArchiveReference);

        return snapshot with
        {
            SourceRelease = new ManualUpdateSourceRelease(
                source.AppliedReleaseId, source.RustBuildId, source.CleanRustArchiveReference),
            RustBuildId = source.RustBuildId,
            StageResults = snapshot.StageResults with { Source = source }
        };
    }
}
