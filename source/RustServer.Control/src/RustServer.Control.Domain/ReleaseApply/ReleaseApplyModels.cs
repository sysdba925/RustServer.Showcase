namespace RustServer.Control.Domain.ReleaseApply;

/// <summary>The immutable Rust/Oxide pair selected from one published release.</summary>
public sealed record ReleasePackage(
    string ReleaseId,
    string RustBuildId,
    string OxideVersion,
    ReleaseArchive RustArchive,
    ReleaseArchive OxideArchive);

/// <summary>Asset metadata from the published manifest, verified by the cache implementation.</summary>
public sealed record ReleaseArchive(string FileName, string Sha256, long SizeBytes);

/// <summary>Durable identifier of the current concrete state. Not an execution strategy.</summary>
public enum ReleaseApplyStage
{
    Selected,
    Downloaded,
    Extracted,
    RustApplied,
    OxideApplied,
    Verified,
    Completed
}

public enum ReleaseApplyExecution
{
    Ready,
    Running,
    Failed
}

/// <summary>
/// Persisted workflow snapshot. No state instances or provider-specific objects are serialized.
/// A completed stage is recorded only after that state's execution and snapshot write succeed.
/// </summary>
public sealed record ReleaseApplySession(
    Guid Id,
    ReleasePackage Release,
    ReleaseApplyStage Stage,
    ReleaseApplyExecution Execution,
    string? Error,
    bool RequiresReconciliation);

public sealed class ReleaseApplyTransitionException : InvalidOperationException
{
    public ReleaseApplyTransitionException(string message)
        : base(message)
    {
    }

    public ReleaseApplyTransitionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
