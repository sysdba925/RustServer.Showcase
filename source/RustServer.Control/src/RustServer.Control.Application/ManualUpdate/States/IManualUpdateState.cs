using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Application.ManualUpdate.States;

/// <summary>
/// One executable workflow stage. UI navigation and operation progress are separate concerns.
/// Each state validates its own prerequisites and operation outcome, then names its successor.
/// </summary>
public interface IManualUpdateState
{
    ManualUpdateStage Stage { get; }
    ManualUpdateOperationType OperationType { get; }
    IManualUpdateState? NextState { get; }

    void ValidatePrerequisites(ManualUpdateWorkflowSnapshot snapshot);

    ManualUpdateWorkflowSnapshot ApplySuccessfulResult(
        ManualUpdateWorkflowSnapshot snapshot,
        ManualUpdateOperationSnapshot operation,
        ManualUpdateOperationResult result);
}
