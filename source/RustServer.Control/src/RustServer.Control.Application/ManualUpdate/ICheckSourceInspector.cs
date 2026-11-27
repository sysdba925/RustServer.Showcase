using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Application.ManualUpdate;

/// <summary>
/// Read-only source inspection. Release Apply owns the installed record, published
/// manifest lookup and clean archive verification; Manual Update owns the workflow.
/// </summary>
public interface ICheckSourceInspector
{
    Task<ReleasePackage> ValidateAppliedReleaseAsync(CancellationToken cancellationToken = default);

    /// <summary>Returns a reference to bytes that were actually SHA-256 and ZIP verified.</summary>
    Task<string> VerifyCleanRustArchiveAsync(
        ReleasePackage appliedRelease, CancellationToken cancellationToken = default);
}

public sealed class CheckSourceException(string code, string message) : IOException(message)
{
    public string Code { get; } = code;
}
