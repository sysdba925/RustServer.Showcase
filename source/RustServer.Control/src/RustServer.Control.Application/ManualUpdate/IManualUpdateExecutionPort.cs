using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Application.ManualUpdate;

/// <summary>
/// Each concrete executor registers for exactly one operation type.
/// It receives only a durably committed operation ID, then its worker runs it.
/// Commands without a concrete adapter remain unimplemented.
/// </summary>
public interface IManualUpdateExecutionPort
{
    ManualUpdateOperationType Type { get; }

    bool TryDispatch(Guid operationId);
}

/// <summary>A command submission never implies success of the actual operation.</summary>
public enum ManualUpdateSubmissionStatus
{
    Accepted,
    NotImplemented,
    Conflict
}

public sealed record ManualUpdateSubmission(
    ManualUpdateSubmissionStatus Status,
    Guid? OperationId = null,
    Guid? WorkflowId = null,
    string? Error = null)
{
    public static ManualUpdateSubmission NotImplemented() =>
        new(ManualUpdateSubmissionStatus.NotImplemented);

    public static ManualUpdateSubmission Conflict(string error) =>
        new(ManualUpdateSubmissionStatus.Conflict, Error: error);

    public static ManualUpdateSubmission Accepted(Guid operationId, Guid workflowId) =>
        new(ManualUpdateSubmissionStatus.Accepted, operationId, workflowId);
}
