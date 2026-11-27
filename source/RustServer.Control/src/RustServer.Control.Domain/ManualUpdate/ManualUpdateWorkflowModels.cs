namespace RustServer.Control.Domain.ManualUpdate;

public enum ManualUpdateWorkflowStatus
{
    Idle,
    RunningOperation,
    WaitingForOperator,
    Interrupted,
    Failed,
    Completed
}

public enum ManualUpdateStage
{
    Source,
    UpdateRust,
    ApplyRust,
    Oxide,
    CreateRelease
}

/// <summary>Verified installed source, never selected by Manual Update itself.</summary>
public sealed record ManualUpdateSourceRelease(
    string ReleaseId,
    string RustBuildId,
    string CleanRustArchiveReference);

/// <summary>Draft identity and integrity metadata. Not a local filesystem operation.</summary>
public sealed record ManualUpdateDraftArtifact(string Reference, string Sha256, long SizeBytes);

public sealed record ManualUpdateDraftReferences(
    ManualUpdateDraftArtifact? Rust,
    ManualUpdateDraftArtifact? Oxide);

public sealed record ManualUpdateStageResults(
    CheckSourceResult? Source,
    PrepareRustResult? PrepareRust,
    ApplyRustResult? ApplyRust,
    ApplyOxideResult? ApplyOxide,
    PublishReleaseResult? PublishRelease);

/// <summary>
/// Pure, JSON-serializable persistence snapshot. The caller supplies identities;
/// no clocks, I/O, or service dependencies are involved in transitions.
/// </summary>
public sealed record ManualUpdateWorkflowSnapshot(
    Guid WorkflowId,
    ManualUpdateWorkflowStatus Status,
    ManualUpdateStage CurrentStage,
    IReadOnlyList<ManualUpdateStage> CompletedStages,
    ManualUpdateSourceRelease? SourceRelease,
    string? RustBuildId,
    string? OxideVersionId,
    string? PreparedRustWorkspaceReference,
    ManualUpdateDraftReferences Drafts,
    ManualUpdateStageResults StageResults,
    IReadOnlyList<ManualUpdateOperationSnapshot> OperationHistory,
    ManualUpdateError? LastError);

public sealed class ManualUpdateTransitionException(string message) : InvalidOperationException(message);
