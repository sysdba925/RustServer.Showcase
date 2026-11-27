using RustServer.Control.Domain.Operations;
using RustServer.Control.Domain.ManualUpdate;
using System.Text.Json.Serialization;

/// <summary>
/// Accepted asynchronous update operation.
/// </summary>
/// <param name="Id">Operation identifier used with <c>GET /api/operations/{id}</c>.</param>
/// <param name="Status">Initial operation status.</param>
public sealed record OperationAcceptedResponse(Guid Id, string Status)
{
    public static OperationAcceptedResponse From(Operation operation) =>
        new(operation.Id, operation.Status.ToString());
}

/// <summary>
/// Current state of an asynchronous server-mutation operation.
/// </summary>
/// <param name="Id">Operation identifier.</param>
/// <param name="Type">Operation type.</param>
/// <param name="Status">Current operation status.</param>
/// <param name="CreatedAt">UTC time at which the operation was created.</param>
/// <param name="StartedAt">UTC time at which execution started, or <see langword="null"/> while pending.</param>
/// <param name="FinishedAt">UTC time at which execution completed, or <see langword="null"/> until completion.</param>
/// <param name="ExitCode">Updater process exit code, or <see langword="null"/> until completion.</param>
/// <param name="Error">Failure message, or <see langword="null"/> when the operation has not failed.</param>
/// <param name="WipeResult">Path-free wipe target report, or <see langword="null"/> for non-wipe operations and before wipe completion.</param>
/// <param name="WorkflowId">Manual Update workflow ID; omitted for existing operations.</param>
/// <param name="Step">Current Manual Update execution step.</param>
/// <param name="Description">Current Manual Update activity description.</param>
/// <param name="Progress">Known percentage, or null for indeterminate progress.</param>
/// <param name="Logs">Persisted Manual Update operation logs.</param>
/// <param name="ErrorDetails">Structured Manual Update error alongside the existing error string.</param>
/// <param name="Result">Typed Manual Update operation result, if execution has completed.</param>
public sealed record OperationResponse(
    Guid Id,
    string Type,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    int? ExitCode,
    string? Error,
    WipeOperationResultResponse? WipeResult,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? WorkflowId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Step = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Progress = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Logs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ManualUpdateError? ErrorDetails = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ManualUpdateOperationResult? Result = null)
{
    public static OperationResponse From(ManualUpdateOperationSnapshot operation) =>
        new(
            operation.OperationId,
            operation.Type.ToString(),
            operation.Status.ToString(),
            operation.CreatedAt ?? DateTimeOffset.UnixEpoch,
            operation.StartedAt,
            operation.FinishedAt,
            null,
            operation.Error?.Message,
            null,
            operation.WorkflowId,
            operation.Step,
            operation.Description,
            operation.Progress,
            operation.Logs,
            operation.Error,
            operation.Result);

    public static OperationResponse From(Operation operation) =>
        new(
            operation.Id,
            operation.Type.ToString(),
            operation.Status.ToString(),
            operation.CreatedAt,
            operation.StartedAt,
            operation.FinishedAt,
            operation.ExitCode,
            operation.Error,
            operation.WipeResult is null ? null : WipeOperationResultResponse.From(operation.WipeResult));
}
