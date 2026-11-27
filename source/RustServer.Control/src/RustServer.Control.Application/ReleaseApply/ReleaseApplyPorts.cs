using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Application.ReleaseApply;

/// <summary>Reads published release metadata and assets from the configured remote provider.</summary>
public sealed record ReleaseSummary(string Id, string Name);

public interface IReleaseRemoteStorage
{
    Task<IReadOnlyList<ReleaseSummary>> ListReleasesAsync(CancellationToken cancellationToken = default);

    Task<ReleasePackage> GetReleaseAsync(string releaseId, CancellationToken cancellationToken = default);

    Task<Stream> OpenArchiveAsync(
        string releaseId, ReleaseArchive archive, CancellationToken cancellationToken = default);
}

/// <summary>
/// Owns verified, reusable local Rust and Oxide archive cache. Downloads missing or invalid
/// assets via the remote provider and checks their manifest checksums. Never touches Runtime.
/// </summary>
public interface IReleaseArchiveCache
{
    Task EnsureCachedAsync(
        ReleasePackage release,
        IReleaseRemoteStorage remote,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Owns isolated clean extraction roots for Rust and Oxide. Rebuilds them from cached archives.
/// Never copies files into the running server's directory.
/// </summary>
public interface IReleaseWorkspace
{
    Task PrepareAsync(Guid attemptId, ReleasePackage release, CancellationToken cancellationToken = default);

    Task<ReleaseWorkspaceRoots> GetRootsAsync(Guid attemptId, CancellationToken cancellationToken = default);
}

public sealed record ReleaseWorkspaceRoots(string RustRoot, string OxideRoot);

/// <summary>
/// Replaces Rust-owned top-level Runtime directories with clean source directories.
/// Overwrites matching Runtime root files and preserves unrelated top-level entries.
/// </summary>
public interface IRustRuntimeApplier
{
    /// <summary>Validate all policies and Runtime targets before the first write.</summary>
    Task ValidateAsync(string cleanRustRoot, CancellationToken cancellationToken = default);

    Task ApplyAsync(string cleanRustRoot, CancellationToken cancellationToken = default);
}

/// <summary>Overlays only Oxide files on an already installed Rust Runtime.</summary>
public interface IOxideRuntimeApplier
{
    Task ApplyAsync(string cleanOxideRoot, CancellationToken cancellationToken = default);
}

/// <summary>Verifies that Runtime contains both expected versions from the same release.</summary>
public interface IReleaseInstallationVerifier
{
    Task VerifyAsync(ReleasePackage release, Guid attemptId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Atomically records the verified installed pair and invalidates pending Manual Update
/// even when the same release was reapplied. No commit occurs before verification.
/// </summary>
public interface IReleaseApplyCommitter
{
    Task CommitAsync(ReleasePackage release, Guid attemptId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Stores the current attempt durably and serializes only ReleaseApplySession data.
/// A persisted Running state is interrupted and requires explicit recovery on next startup.
/// </summary>
public interface IReleaseApplySessionStore
{
    Task<ReleaseApplySession?> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(ReleaseApplySession session, CancellationToken cancellationToken = default);

    /// <summary>
    /// Clears the selected workflow; installed release metadata and Runtime remain unchanged.
    /// </summary>
    Task ClearAsync(CancellationToken cancellationToken = default);
}
