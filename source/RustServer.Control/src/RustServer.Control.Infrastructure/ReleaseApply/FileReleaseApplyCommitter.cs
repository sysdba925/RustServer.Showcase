using System.Text.Json;
using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Infrastructure.ReleaseApply;

/// <summary>Atomically records the installed pair and the Manual Update reset epoch.</summary>
public sealed class FileReleaseApplyCommitter : IReleaseApplyCommitter
{
    private readonly string _path;

    public FileReleaseApplyCommitter(ReleaseApplyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _path = string.Empty;

        if (!string.IsNullOrWhiteSpace(options.StateRoot))
        {
            _path = Path.Combine(options.StateRoot, "installed-release.json");
        }
    }

    public Task CommitAsync(
        ReleasePackage release, Guid attemptId, CancellationToken cancellationToken = default) =>
        WriteAsync(new InstalledRelease(release, attemptId, DateTimeOffset.UtcNow, attemptId),
            cancellationToken);

    public Task CommitManualPublicationAsync(
        ReleasePackage release, Guid operationId, Guid existingEpoch,
        CancellationToken cancellationToken = default)
    {
        if (existingEpoch == Guid.Empty)
        {
            throw new ArgumentException("The installed Release reset epoch must be nonempty.");
        }

        return WriteAsync(new InstalledRelease(
            release, operationId, DateTimeOffset.UtcNow, existingEpoch), cancellationToken);
    }

    private async Task WriteAsync(InstalledRelease installedRelease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(installedRelease.Release);

        if (string.IsNullOrWhiteSpace(_path))
        {
            throw new ArgumentException(
                "Environment variable 'RUSTSERVER_RELEASE_APPLY_STATE_ROOT' is required for the installed-release record.",
                nameof(ReleaseApplyOptions.StateRoot));
        }

        var directory = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(directory);

        var temporaryPath = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(
                temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, installedRelease, cancellationToken: cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    public sealed record InstalledRelease(
        ReleasePackage Release,
        Guid AttemptId,
        DateTimeOffset InstalledAt,
        Guid ManualUpdateResetEpoch);
}
