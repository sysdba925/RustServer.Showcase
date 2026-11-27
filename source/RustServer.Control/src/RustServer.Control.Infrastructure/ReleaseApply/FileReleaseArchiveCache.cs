using System.IO.Compression;
using System.Security.Cryptography;
using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Infrastructure.ReleaseApply;

/// <summary>Downloads release archives to a temporary file and verifies their SHA-256 before caching.</summary>
public sealed class FileReleaseArchiveCache : IReleaseArchiveCache
{
    private readonly ReleaseApplyFileLayout _layout;

    public FileReleaseArchiveCache(ReleaseApplyFileLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        _layout = layout;
    }

    public async Task EnsureCachedAsync(
        ReleasePackage release,
        IReleaseRemoteStorage remote,
        CancellationToken cancellationToken = default)
    {
        await EnsureArchiveAsync(release, release.RustArchive, remote, cancellationToken);
        await EnsureArchiveAsync(release, release.OxideArchive, remote, cancellationToken);
    }

    /// <summary>
    /// Verifies a Rust-only source archive. Reuses Release Apply's cache and actual
    /// byte checksum verification, then validates ZIP entries without extraction.
    /// Oxide is deliberately not downloaded and Runtime is never accessed.
    /// </summary>
    public async Task<string> EnsureVerifiedRustAsync(
        ReleasePackage release,
        IReleaseRemoteStorage remote,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(remote);

        await EnsureArchiveAsync(release, release.RustArchive, remote, cancellationToken);
        var path = _layout.CachedArchive(release.ReleaseId, release.RustArchive.FileName);

        if (!await VerifyAsync(path, release.RustArchive, cancellationToken))
        {
            throw new InvalidDataException(
                $"Clean Rust archive '{release.RustArchive.FileName}' did not pass SHA-256 and size verification.");
        }

        await VerifyUsableZipAsync(path, cancellationToken);
        return path;
    }

    private static async Task VerifyUsableZipAsync(string path, CancellationToken cancellationToken)
    {
        // A matching SHA-256 for malformed ZIP bytes is not enough to use the source.
        using var zip = ZipFile.OpenRead(path);
        var hasFiles = false;

        foreach (var entry in zip.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = entry.FullName;
            var symlink = ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000;
            var unsafeName = string.IsNullOrWhiteSpace(name) ||
                name.Contains((char)92) || name.StartsWith('/') || name.Contains(':') ||
                name.Split('/').Any(segment => segment is "." or "..");

            if (symlink || unsafeName)
            {
                throw new InvalidDataException(
                    $"Clean Rust archive contains an unsafe ZIP entry '{name}'.");
            }

            if (name.EndsWith('/'))
            {
                continue;
            }

            hasFiles = true;
            await using var input = entry.Open();
            await input.CopyToAsync(Stream.Null, cancellationToken);
        }

        if (!hasFiles)
        {
            throw new InvalidDataException("Clean Rust archive contains no usable files.");
        }
    }

    private async Task EnsureArchiveAsync(
        ReleasePackage release,
        ReleaseArchive archive,
        IReleaseRemoteStorage remote,
        CancellationToken cancellationToken)
    {
        var archivePath = _layout.CachedArchive(release.ReleaseId, archive.FileName);
        var archiveDirectory = Path.GetDirectoryName(archivePath)!;
        Directory.CreateDirectory(archiveDirectory);

        if (await VerifyAsync(archivePath, archive, cancellationToken))
        {
            return;
        }

        var temporaryPath = archivePath + "." + Guid.NewGuid().ToString("N") + ".part";

        try
        {
            await using (var input = await remote.OpenArchiveAsync(
                release.ReleaseId, archive, cancellationToken))
            await using (var output = new FileStream(
                temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous))
            {
                await input.CopyToAsync(output, cancellationToken);
                await output.FlushAsync(cancellationToken);
                output.Flush(flushToDisk: true);
            }

            var verified = await VerifyAsync(temporaryPath, archive, cancellationToken);

            if (!verified)
            {
                throw new InvalidDataException(
                    $"Downloaded archive '{archive.FileName}' from release '{release.ReleaseId}' " +
                    $"does not match its expected SHA-256 '{archive.Sha256}' or size '{archive.SizeBytes}'. " +
                    $"Temporary file: '{temporaryPath}'.");
            }

            File.Move(temporaryPath, archivePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    public static async Task<bool> VerifyAsync(
        string path,
        ReleaseArchive archive,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        ReleaseFileSafety.RejectLink(path);
        await using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.Read,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan);

        if (stream.Length != archive.SizeBytes)
        {
            return false;
        }

        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        var checksum = Convert.ToHexString(hash);

        return string.Equals(checksum, archive.Sha256, StringComparison.OrdinalIgnoreCase);
    }
}
