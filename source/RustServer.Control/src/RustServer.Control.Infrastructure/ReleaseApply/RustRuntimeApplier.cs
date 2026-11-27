using RustServer.Control.Application.ReleaseApply;

namespace RustServer.Control.Infrastructure.ReleaseApply;

/// <summary>
/// Materializes clean Rust paths under a validated Protected Paths policy.
/// Replacement directories are staged before activation; merge-preserved
/// Runtime files remain in place with their content and metadata intact.
/// </summary>
public sealed class RustRuntimeApplier : IRustRuntimeApplier
{
    private readonly ReleaseApplyOptions _options;

    public RustRuntimeApplier(ReleaseApplyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    public Task ValidateAsync(string cleanRustRoot, CancellationToken cancellationToken = default)
    {
        _ = CheckBeforeWrite(cleanRustRoot, cancellationToken);
        return Task.CompletedTask;
    }

    private (ProtectedPathRules Rules, string[] Directories, string[] Files) CheckBeforeWrite(
        string cleanRustRoot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Do not create even a temporary file in Runtime until the complete
        // policy, source tree and every existing destination have been checked.
        var policy = ProtectedPathRules.Load(_options.ProtectedPathsFile);
        ReleaseFileSafety.RequirePlainDirectory(_options.RuntimeRoot);
        ReleaseFileSafety.RequirePlainDirectory(cleanRustRoot);
        ReleaseFileSafety.RequireDisjoint(_options.RuntimeRoot, cleanRustRoot);

        var directories = Directory.GetDirectories(cleanRustRoot);
        var files = Directory.GetFiles(cleanRustRoot);
        if (directories.Length == 0 && files.Length == 0)
        {
            throw new InvalidDataException(
                $"The clean Rust source '{cleanRustRoot}' contains no top-level files or directories.");
        }

        ReleaseFileSafety.RejectLinksRecursive(cleanRustRoot);
        Preflight(policy, cleanRustRoot, directories, files);
        return (policy, directories, files);
    }

    public Task ApplyAsync(string cleanRustRoot, CancellationToken cancellationToken = default)
    {
        var (policy, directories, files) = CheckBeforeWrite(cleanRustRoot, cancellationToken);
        foreach (var source in directories)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var name = Path.GetFileName(source);
            var destination = Path.Combine(_options.RuntimeRoot, name);
            if (policy.Resolve(name) == ProtectedPathAction.MergePreserveExisting)
            {
                MergeDirectory(policy, source, destination, name, cancellationToken);
            }
            else
            {
                ReplaceDirectory(policy, source, destination, name, cancellationToken);
            }
        }

        foreach (var source in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var name = Path.GetFileName(source);
            var destination = Path.Combine(_options.RuntimeRoot, name);
            if (policy.Resolve(name) == ProtectedPathAction.MergePreserveExisting &&
                File.Exists(destination))
            {
                continue;
            }

            ReleaseFileSafety.CopyRuntimeFile(source, destination,
                forceExecutable: name == "RustDedicated");
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Merge does not re-create existing Runtime files: their bytes, inode,
    /// ownership, ACL and timestamps remain untouched. Nested replace rules
    /// (notably cfg/ai/) still activate a clean staged directory.
    /// </summary>
    private static void MergeDirectory(
        ProtectedPathRules policy, string source, string destination,
        string relative, CancellationToken cancellationToken)
    {
        ReleaseFileSafety.PrepareRuntimeDirectory(destination);
        foreach (var file in Directory.GetFiles(source))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = Path.GetFileName(file);
            var target = Path.Combine(destination, name);
            var action = policy.Resolve(relative + "/" + name);
            if (action == ProtectedPathAction.MergePreserveExisting && File.Exists(target))
            {
                continue;
            }

            ReleaseFileSafety.CopyRuntimeFile(file, target);
        }

        foreach (var directory in Directory.GetDirectories(source))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = Path.GetFileName(directory);
            var target = Path.Combine(destination, name);
            var nested = relative + "/" + name;
            if (policy.Resolve(nested) == ProtectedPathAction.MergePreserveExisting)
            {
                MergeDirectory(policy, directory, target, nested, cancellationToken);
            }
            else
            {
                ReplaceDirectory(policy, directory, target, nested, cancellationToken);
            }
        }
    }

    private static void ReplaceDirectory(
        ProtectedPathRules policy, string source, string destination,
        string relative, CancellationToken cancellationToken)
    {
        var parent = Path.GetDirectoryName(destination)!;
        var prepared = Path.Combine(parent,
            ".rustserver-" + Guid.NewGuid().ToString("N") + ".new");
        try
        {
            BuildDirectorySnapshot(policy, source,
                Directory.Exists(destination) ? destination : null,
                prepared, relative, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            if (Directory.Exists(destination))
            {
                Directory.Delete(destination, recursive: true);
            }

            Directory.Move(prepared, destination);
        }
        finally
        {
            if (Directory.Exists(prepared))
            {
                Directory.Delete(prepared, recursive: true);
            }
        }
    }

    private void Preflight(
        ProtectedPathRules policy, string sourceRoot, string[] directories, string[] files)
    {
        // All source paths, including empty directories, are validated before
        // changing Runtime. Mandatory denied roots cannot be bypassed by JSON.
        foreach (var source in Directory.EnumerateFileSystemEntries(
                     sourceRoot, "*", SearchOption.AllDirectories).Concat(directories).Concat(files))
        {
            var relative = Path.GetRelativePath(sourceRoot, source).Replace('\\', '/');
            if (policy.Resolve(relative) == ProtectedPathAction.DenyRust)
            {
                throw new InvalidDataException(
                    $"Rust source must not deploy protected path '{relative}' (deny-rust).");
            }
        }

        foreach (var source in directories)
        {
            var target = Path.Combine(_options.RuntimeRoot, Path.GetFileName(source));
            if (File.Exists(target))
            {
                throw new InvalidDataException(
                    $"Rust source directory '{source}' conflicts with Runtime file '{target}'.");
            }

            if (Directory.Exists(target))
            {
                ReleaseFileSafety.RejectLinksRecursive(target);
            }

            CheckTreeCollisions(source, Directory.Exists(target) ? target : null);
        }

        foreach (var source in files)
        {
            var target = Path.Combine(_options.RuntimeRoot, Path.GetFileName(source));
            if (Directory.Exists(target))
            {
                throw new InvalidDataException(
                    $"Rust source file '{source}' conflicts with Runtime directory '{target}'.");
            }

            if (File.Exists(target))
            {
                ReleaseFileSafety.RejectLink(target);
            }
        }
    }

    private static void CheckTreeCollisions(string source, string? existing)
    {
        if (existing is null)
        {
            return;
        }

        foreach (var sourceFile in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(existing, Path.GetRelativePath(source, sourceFile));
            if (Directory.Exists(target))
            {
                throw new InvalidDataException(
                    $"Rust source file '{sourceFile}' conflicts with Runtime directory '{target}'.");
            }
        }

        foreach (var sourceDirectory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(existing, Path.GetRelativePath(source, sourceDirectory));
            if (File.Exists(target))
            {
                throw new InvalidDataException(
                    $"Rust source directory '{sourceDirectory}' conflicts with Runtime file '{target}'.");
            }
        }
    }

    private static void BuildDirectorySnapshot(
        ProtectedPathRules policy, string? source, string? existing, string output,
        string relative, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ReleaseFileSafety.PrepareRuntimeDirectory(output);

        var sourceFiles = source is null ? Array.Empty<string>() : Directory.GetFiles(source);
        var existingFiles = existing is null ? Array.Empty<string>() : Directory.GetFiles(existing);
        var fileNames = sourceFiles.Concat(existingFiles)
            .Select(path => Path.GetFileName(path)!).Distinct(PathComparer);

        foreach (var name in fileNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relativeFile = relative + "/" + name;
            var action = policy.Resolve(relativeFile);
            var incoming = source is null ? null : Path.Combine(source, name);
            var old = existing is null ? null : Path.Combine(existing, name);
            var hasIncoming = incoming is not null && File.Exists(incoming);
            var hasOld = old is not null && File.Exists(old);

            if (hasIncoming && action == ProtectedPathAction.DenyRust)
            {
                throw new InvalidDataException($"Rust source contains denied path '{relativeFile}'.");
            }

            var selected = action == ProtectedPathAction.MergePreserveExisting && hasOld
                ? old : hasIncoming ? incoming : null;

            if (selected is not null)
            {
                ReleaseFileSafety.CopyRuntimeFile(selected, Path.Combine(output, name!));
            }
        }

        var sourceDirs = source is null ? Array.Empty<string>() : Directory.GetDirectories(source);
        var existingDirs = existing is null ? Array.Empty<string>() : Directory.GetDirectories(existing);
        var directoryNames = sourceDirs.Concat(existingDirs)
            .Select(path => Path.GetFileName(path)!).Distinct(PathComparer);

        foreach (var name in directoryNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relativeDirectory = relative + "/" + name;
            var nextSource = source is null ? null : Path.Combine(source, name);
            var nextExisting = existing is null ? null : Path.Combine(existing, name);
            var hasSource = nextSource is not null && Directory.Exists(nextSource);
            var hasExisting = nextExisting is not null && Directory.Exists(nextExisting);
            var action = policy.Resolve(relativeDirectory);

            if (hasSource && action == ProtectedPathAction.DenyRust)
            {
                throw new InvalidDataException($"Rust source contains denied path '{relativeDirectory}'.");
            }

            if (!hasSource && action != ProtectedPathAction.MergePreserveExisting &&
                !policy.HasPreservedDescendant(relativeDirectory))
            {
                continue;
            }

            BuildDirectorySnapshot(policy,
                hasSource ? nextSource : null,
                hasExisting ? nextExisting : null,
                Path.Combine(output, name!), relativeDirectory, cancellationToken);
        }
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
