using System.Text.Json;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Domain.ReleaseApply;
using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Infrastructure.ManualUpdate;

/// <summary>
/// Inspects the Release Apply commit record and the published manifest. Never
/// attempts to infer the source from Runtime or select an alternative release.
/// </summary>
public sealed class ReleaseApplyCheckSourceInspector(
    ReleaseApplyOptions options,
    IReleaseRemoteStorage remote,
    FileReleaseArchiveCache cache) : ICheckSourceInspector
{
    public async Task<ReleasePackage> ValidateAppliedReleaseAsync(
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(options.StateRoot) ||
            !Path.IsPathFullyQualified(options.StateRoot))
        {
            throw new CheckSourceException("ConfigurationInvalid",
                "Configure RUSTSERVER_RELEASE_APPLY_STATE_ROOT before checking the Manual Update source.");
        }

        var recordPath = Path.Combine(options.StateRoot, "installed-release.json");
        if (!File.Exists(recordPath))
        {
            throw new CheckSourceException("NoAppliedRelease",
                "No published Release is applied. Perform Release Apply first, then check the source again.");
        }

        FileReleaseApplyCommitter.InstalledRelease? installed;
        try
        {
            await using var stream = File.OpenRead(recordPath);
            installed = await JsonSerializer.DeserializeAsync<FileReleaseApplyCommitter.InstalledRelease>(
                stream, cancellationToken: cancellationToken);
        }
        catch (JsonException exception)
        {
            throw new CheckSourceException("CorruptAppliedRelease",
                $"The Release Apply installation record is not valid JSON: {exception.Message}");
        }

        if (installed is null ||
            installed.AttemptId == Guid.Empty ||
            installed.ManualUpdateResetEpoch != installed.AttemptId ||
            installed.InstalledAt == default ||
            installed.Release is null)
        {
            throw new CheckSourceException("CorruptAppliedRelease",
                "The Release Apply installation record is incomplete or inconsistent. Reapply the published Release.");
        }

        var applied = installed.Release;
        if (string.IsNullOrWhiteSpace(applied.ReleaseId) ||
            applied.ReleaseId != applied.ReleaseId.Trim() ||
            applied.ReleaseId.Any(char.IsControl) ||
            string.IsNullOrWhiteSpace(applied.RustBuildId) ||
            !applied.RustBuildId.All(char.IsAsciiDigit) ||
            !ulong.TryParse(applied.RustBuildId, out var build) || build == 0 ||
            string.IsNullOrWhiteSpace(applied.OxideVersion) ||
            applied.RustArchive is null || applied.OxideArchive is null ||
            !ValidArchive(applied.RustArchive, options.RustAsset) ||
            !ValidArchive(applied.OxideArchive, options.OxideAsset))
        {
            throw new CheckSourceException("CorruptAppliedRelease",
                "The applied Release identity, Rust Build ID or archive metadata is invalid. Reapply the published Release.");
        }

        // GetReleaseAsync validates GitHub publication, the manifest tag/format,
        // and each asset's declared size, name and SHA-256 metadata.
        ReleasePackage published;
        try
        {
            published = await remote.GetReleaseAsync(applied.ReleaseId, cancellationToken);
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException)
        {
            throw new CheckSourceException("InvalidReleaseManifest",
                $"The published Release manifest is invalid: {exception.Message}");
        }

        if (published is null ||
            published.ReleaseId != applied.ReleaseId ||
            published.RustBuildId != applied.RustBuildId ||
            published.OxideVersion != applied.OxideVersion ||
            !SameArchive(published.RustArchive, applied.RustArchive) ||
            !SameArchive(published.OxideArchive, applied.OxideArchive))
        {
            throw new CheckSourceException("ReleaseMetadataMismatch",
                "The applied Release and its current published manifest describe different Rust/Oxide identities or archives. Reapply a valid published Release.");
        }

        return applied;
    }

    public async Task<string> VerifyCleanRustArchiveAsync(
        ReleasePackage appliedRelease, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(appliedRelease);

        try
        {
            // Reuses Release Apply's cache, SHA-256, size check and remote asset fetch.
            // This verifies actual local bytes even if the archive was already cached.
            return await cache.EnsureVerifiedRustAsync(appliedRelease, remote, cancellationToken);
        }
        catch (InvalidDataException exception)
        {
            throw new CheckSourceException("CleanArchiveInvalid",
                $"The clean Rust archive is invalid: {exception.Message}");
        }
        catch (FileNotFoundException exception)
        {
            throw new CheckSourceException("CleanArchiveUnavailable",
                $"The clean Rust archive is unavailable: {exception.Message}");
        }
    }

    private static bool ValidArchive(ReleaseArchive archive, string expectedName) =>
        archive.FileName == expectedName &&
        archive.SizeBytes > 0 &&
        archive.Sha256 is { Length: 64 } &&
        archive.Sha256.All(char.IsAsciiHexDigit);

    private static bool SameArchive(ReleaseArchive? left, ReleaseArchive right) =>
        left is not null &&
        left.FileName == right.FileName &&
        left.SizeBytes == right.SizeBytes &&
        string.Equals(left.Sha256, right.Sha256, StringComparison.OrdinalIgnoreCase);
}
