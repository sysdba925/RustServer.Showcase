using System.Text.Json.Serialization;

namespace RustServer.Control.Domain.ManualUpdate;

public enum ManualUpdateOperationType
{
    CheckSource,
    PrepareRust,
    ApplyRust,
    ApplyOxide,
    PublishRelease
}

public enum ManualUpdateOperationStatus
{
    Queued,
    Running,
    Completed,
    Failed,
    Interrupted
}

public enum ManualUpdatePreparationMode
{
    SteamCMD,
    KeepCurrent
}

public sealed record ManualUpdateError(string Code, string Message);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$kind")]
[JsonDerivedType(typeof(CheckSourceResult), "checkSource")]
[JsonDerivedType(typeof(PrepareRustResult), "prepareRust")]
[JsonDerivedType(typeof(ApplyRustResult), "applyRust")]
[JsonDerivedType(typeof(ApplyOxideResult), "applyOxide")]
[JsonDerivedType(typeof(PublishReleaseResult), "publishRelease")]
public abstract record ManualUpdateOperationResult;

public sealed record CheckSourceResult(
    string AppliedReleaseId,
    string RustBuildId,
    string CleanRustArchiveReference) : ManualUpdateOperationResult;

public sealed record PrepareRustResult(
    ManualUpdatePreparationMode Mode,
    string RustBuildId,
    string PreparedWorkspaceReference,
    ManualUpdateDraftArtifact RustDraft) : ManualUpdateOperationResult;

public sealed record ApplyRustResult(
    string RustBuildId,
    bool ReusedExistingRuntime = false) : ManualUpdateOperationResult;

public sealed record ApplyOxideResult(
    string OxideVersionId,
    ManualUpdateDraftArtifact OxideDraft) : ManualUpdateOperationResult;

public sealed record PublishReleaseResult(string ReleaseId) : ManualUpdateOperationResult;

/// <summary>
/// One independently tracked operation. Step names are validated against the
/// operation-specific enums; a null progress value means indeterminate progress.
/// </summary>
public sealed record ManualUpdateOperationSnapshot(
    Guid OperationId,
    Guid WorkflowId,
    ManualUpdateOperationType Type,
    ManualUpdateOperationStatus Status,
    ManualUpdatePreparationMode? PreparationMode,
    string? SelectedOxideVersionId,
    string? Step,
    string Description,
    int? Progress,
    IReadOnlyList<string> Logs,
    ManualUpdateError? Error,
    ManualUpdateOperationResult? Result,
    bool RequiresReconciliation)
{
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
}
