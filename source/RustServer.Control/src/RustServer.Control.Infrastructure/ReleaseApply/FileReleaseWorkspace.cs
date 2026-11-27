using System.IO.Compression;
using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Infrastructure.ReleaseApply;

/// <summary>Extracts each verified archive into its own clean workspace for an attempt.</summary>
public sealed class FileReleaseWorkspace : IReleaseWorkspace
{
    private readonly ReleaseApplyFileLayout _layout;

    public FileReleaseWorkspace(ReleaseApplyFileLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        _layout = layout;
    }

    public async Task PrepareAsync(
        Guid attemptId,
        ReleasePackage release,
        CancellationToken cancellationToken = default)
    {
        var attemptDirectory = _layout.AttemptDirectory(attemptId);

        if (Directory.Exists(attemptDirectory))
        {
            ReleaseFileSafety.RejectLinksRecursive(attemptDirectory);
            Directory.Delete(attemptDirectory, recursive: true);
        }

        try
        {
            var rustArchive = _layout.CachedArchive(release.ReleaseId, release.RustArchive.FileName);
            var oxideArchive = _layout.CachedArchive(release.ReleaseId, release.OxideArchive.FileName);
            var rustDirectory = _layout.RustWorkspace(attemptId);
            var oxideDirectory = _layout.OxideWorkspace(attemptId);

            await ExtractAsync(rustArchive, release.RustArchive, rustDirectory, cancellationToken);
            await ExtractAsync(oxideArchive, release.OxideArchive, oxideDirectory, cancellationToken);
        }
        catch
        {
            if (Directory.Exists(attemptDirectory))
            {
                Directory.Delete(attemptDirectory, recursive: true);
            }

            throw;
        }
    }

    public Task<ReleaseWorkspaceRoots> GetRootsAsync(
        Guid attemptId,
        CancellationToken cancellationToken = default)
    {
        var rustDirectory = _layout.RustWorkspace(attemptId);
        var oxideDirectory = _layout.OxideWorkspace(attemptId);

        if (!Directory.Exists(rustDirectory) || !Directory.Exists(oxideDirectory))
        {
            throw new DirectoryNotFoundException(
                $"Release Apply attempt '{attemptId}' does not have both prepared " +
                $"workspaces: Rust '{rustDirectory}', Oxide '{oxideDirectory}'.");
        }

        var roots = new ReleaseWorkspaceRoots(rustDirectory, oxideDirectory);
        return Task.FromResult(roots);
    }

    /// <summary>Restore the Rust source alone, with the same integrity and ZIP safety checks as Release Apply.</summary>
    public async Task<string> PrepareRustAsync(
        Guid operationId, string sourceArchivePath, ReleaseArchive metadata,
        CancellationToken cancellationToken = default)
    {
        if (operationId == Guid.Empty)
        {
            throw new ArgumentException("PrepareRust requires an operation ID.", nameof(operationId));
        }

        var attemptDirectory = _layout.AttemptDirectory(operationId);
        if (Directory.Exists(attemptDirectory))
        {
            throw new IOException($"PrepareRust workspace already exists: '{attemptDirectory}'.");
        }

        var rustDirectory = _layout.RustWorkspace(operationId);
        try
        {
            await ExtractAsync(sourceArchivePath, metadata, rustDirectory, cancellationToken);
            return rustDirectory;
        }
        catch
        {
            if (Directory.Exists(attemptDirectory))
            {
                ReleaseFileSafety.RejectLinksRecursive(attemptDirectory);
                Directory.Delete(attemptDirectory, recursive: true);
            }

            throw;
        }
    }

    /// <summary>Extract one verified Oxide archive into a fresh per-operation workspace.</summary>
    public async Task<string> PrepareOxideAsync(
        Guid operationId, string archivePath, ReleaseArchive metadata,
        CancellationToken cancellationToken = default)
    {
        if (operationId == Guid.Empty)
        {
            throw new ArgumentException("ApplyOxide requires an operation ID.", nameof(operationId));
        }

        var attemptDirectory = _layout.AttemptDirectory(operationId);
        ReleaseFileSafety.RequirePlainDirectory(Path.GetDirectoryName(attemptDirectory)!);
        if (Directory.Exists(attemptDirectory) || File.Exists(attemptDirectory))
        {
            throw new IOException($"ApplyOxide workspace already exists: '{attemptDirectory}'.");
        }

        var oxideDirectory = _layout.OxideWorkspace(operationId);
        try
        {
            await ExtractAsync(archivePath, metadata, oxideDirectory, cancellationToken);
            OxideRuntimeApplier.ValidatePayload(oxideDirectory);
            return oxideDirectory;
        }
        catch
        {
            if (Directory.Exists(attemptDirectory))
            {
                ReleaseFileSafety.RejectLinksRecursive(attemptDirectory);
                Directory.Delete(attemptDirectory, recursive: true);
            }

            throw;
        }
    }

    private static async Task ExtractAsync(
        string archivePath,
        ReleaseArchive metadata,
        string root,
        CancellationToken cancellationToken)
    {
        var verified = await FileReleaseArchiveCache.VerifyAsync(
            archivePath, metadata, cancellationToken);

        if (!verified)
        {
            throw new InvalidDataException(
                $"Refusing to extract unverified archive '{metadata.FileName}' at '{archivePath}'.");
        }

        Directory.CreateDirectory(root);

        var fullRoot = Path.GetFullPath(root);
        var rootPrefix = Path.TrimEndingDirectorySeparator(fullRoot) + Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(archivePath);

        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var isSymbolicLink = ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000;
            var isUnsafeName = entry.FullName.Contains((char)92) ||
                entry.FullName.StartsWith('/') ||
                entry.FullName.Contains(':');

            if (isSymbolicLink || isUnsafeName)
            {
                throw new InvalidDataException(
                    $"Archive '{archivePath}' contains unsafe ZIP entry '{entry.FullName}'.");
            }

            var destination = Path.GetFullPath(Path.Combine(root, entry.FullName));

            if (!destination.StartsWith(rootPrefix, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"ZIP entry '{entry.FullName}' in archive '{archivePath}' escapes workspace '{root}'.");
            }

            if (entry.FullName.EndsWith('/'))
            {
                Directory.CreateDirectory(destination);
                continue;
            }

            var directory = Path.GetDirectoryName(destination)!;
            Directory.CreateDirectory(directory);

            await using var input = entry.Open();
            await using var output = new FileStream(
                destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous);

            await input.CopyToAsync(output, cancellationToken);
        }
    }
}
