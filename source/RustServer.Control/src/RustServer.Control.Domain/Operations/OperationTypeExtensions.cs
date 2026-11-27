namespace RustServer.Control.Domain.Operations;

public static class OperationTypeExtensions
{
    public static bool IsManualUpdate(this OperationType operationType) =>
        operationType is OperationType.ManualCheckSource
            or OperationType.ManualPrepareRust
            or OperationType.ManualApplyRust
            or OperationType.ManualApplyOxide
            or OperationType.ManualPublishRelease;

    public static bool IsServerMutation(this OperationType operationType) =>
        operationType is OperationType.RustUpdate
            or OperationType.OxideUpdate
            or OperationType.Wipe
            or OperationType.ReleaseApply
            or OperationType.ManualCheckSource
            or OperationType.ManualPrepareRust
            or OperationType.ManualApplyRust
            or OperationType.ManualApplyOxide
            or OperationType.ManualPublishRelease;
}
