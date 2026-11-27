namespace RustServer.Plugins.Features.PluginManagement.Runtime;

public sealed partial class RuntimeFiles
{
    private RuntimeAvailability GetAvailability()
    {
        try
        {
            return GetAvailabilityCore();
        }
        catch (RuntimeFilesException exception)
        {
            logger.LogWarning(exception, "Runtime root failed safety validation");
            return new RuntimeAvailability(RuntimeAvailabilityStatus.UnsafePath);
        }
        catch (UnauthorizedAccessException exception)
        {
            logger.LogWarning(exception, "Runtime root is inaccessible");
            return new RuntimeAvailability(RuntimeAvailabilityStatus.UnsafePath);
        }
    }

    private RuntimeAvailability GetAvailabilityCore()
    {
        if (string.IsNullOrWhiteSpace(serverRootPath))
        {
            return new RuntimeAvailability(RuntimeAvailabilityStatus.ServerRootMissing);
        }

        string fullServerRootPath;
        try
        {
            fullServerRootPath = Path.GetFullPath(serverRootPath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return new RuntimeAvailability(RuntimeAvailabilityStatus.UnsafePath);
        }

        if (!Directory.Exists(fullServerRootPath))
        {
            return new RuntimeAvailability(RuntimeAvailabilityStatus.ServerRootMissing);
        }

        if (ContainsReparsePoint(fullServerRootPath))
        {
            return new RuntimeAvailability(RuntimeAvailabilityStatus.UnsafePath);
        }

        var runtimeRootPath = Path.Combine(fullServerRootPath, ManagedFileMapping.ManagedRootDirectoryName);
        if (!Directory.Exists(runtimeRootPath))
        {
            return new RuntimeAvailability(RuntimeAvailabilityStatus.ManagedRootMissing);
        }

        return IsReparsePoint(runtimeRootPath)
            ? new RuntimeAvailability(RuntimeAvailabilityStatus.UnsafePath)
            : new RuntimeAvailability(RuntimeAvailabilityStatus.Available);
    }

    private string GetAvailableRuntimeRootPath()
    {
        var availability = GetAvailability();
        if (!availability.IsAvailable)
        {
            throw new RuntimeFilesException(
                availability.Status,
                "Managed Runtime files are unavailable.");
        }

        return Path.Combine(Path.GetFullPath(serverRootPath), ManagedFileMapping.ManagedRootDirectoryName);
    }

    private string GetRecognizedFilePath(ManagedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        var recognizedFile = mapping.FromRepositoryPath(file.Repository, file.RepositoryRelativePath);
        if (recognizedFile is null ||
            !string.Equals(recognizedFile.RuntimeRelativePath, file.RuntimeRelativePath, StringComparison.Ordinal))
        {
            throw new RuntimeFilesException(
                RuntimeAvailabilityStatus.UnsafePath,
                "The managed file mapping is not recognized.");
        }

        var runtimeRootPath = GetAvailableRuntimeRootPath();
        var pathWithinRuntimeRoot = file.RuntimeRelativePath[
            (ManagedFileMapping.ManagedRootDirectoryName.Length + 1)..];
        var filePath = CombineLogicalPath(runtimeRootPath, pathWithinRuntimeRoot);
        EnsurePathIsWithinRuntimeRoot(runtimeRootPath, filePath);

        return filePath;
    }

    private void EnsureExistingFileIsSafe(string filePath)
    {
        EnsureTargetIsNotUnsafe(filePath);
        if (TryGetAttributes(filePath) is null)
        {
            throw new FileNotFoundException("The managed Runtime file does not exist.", filePath);
        }
    }

    private void EnsureTargetIsNotUnsafe(string filePath)
    {
        var runtimeRootPath = GetAvailableRuntimeRootPath();
        EnsurePathIsWithinRuntimeRoot(runtimeRootPath, filePath);

        var parentDirectoryPath = Path.GetDirectoryName(filePath) ??
            throw new RuntimeFilesException(
                RuntimeAvailabilityStatus.UnsafePath,
                "Managed file path does not have a parent directory.");
        EnsureExistingPathChainIsSafe(runtimeRootPath, parentDirectoryPath);

        var attributes = TryGetAttributes(filePath);
        if (attributes is null)
        {
            return;
        }

        if (attributes.Value.HasFlag(FileAttributes.ReparsePoint) ||
            attributes.Value.HasFlag(FileAttributes.Directory))
        {
            throw new RuntimeFilesException(
                RuntimeAvailabilityStatus.UnsafePath,
                "A managed Runtime file is not a safe regular file.");
        }
    }

    private void EnsureSafeParentDirectory(string directoryPath)
    {
        var runtimeRootPath = GetAvailableRuntimeRootPath();
        EnsurePathIsWithinRuntimeRoot(runtimeRootPath, directoryPath);

        var relativePath = Path.GetRelativePath(runtimeRootPath, directoryPath);
        var currentPath = runtimeRootPath;
        foreach (var segment in relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            if (string.IsNullOrEmpty(segment))
            {
                continue;
            }

            currentPath = Path.Combine(currentPath, segment);
            if (!Directory.Exists(currentPath))
            {
                Directory.CreateDirectory(currentPath);
            }

            EnsureExistingPathIsSafe(currentPath);
        }
    }

    private static string CombineLogicalPath(string rootPath, string logicalPath)
    {
        var segments = logicalPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Aggregate(rootPath, Path.Combine);
    }

    private static void EnsurePathIsWithinRuntimeRoot(string runtimeRootPath, string path)
    {
        var relativePath = Path.GetRelativePath(runtimeRootPath, path);
        if (Path.IsPathRooted(relativePath) ||
            string.Equals(relativePath, "..", StringComparison.Ordinal) ||
            relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
            relativePath.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal))
        {
            throw new RuntimeFilesException(
                RuntimeAvailabilityStatus.UnsafePath,
                "Managed file path is outside the Runtime root.");
        }
    }

    private static void EnsureExistingPathIsSafe(string path)
    {
        if (IsReparsePoint(path))
        {
            throw new RuntimeFilesException(
                RuntimeAvailabilityStatus.UnsafePath,
                "A managed Runtime path contains a symlink or reparse point.");
        }
    }

    private static bool IsReparsePoint(string path) =>
        GetAttributesOrThrow(path).HasFlag(FileAttributes.ReparsePoint);

    private static bool ContainsReparsePoint(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var rootPath = Path.GetPathRoot(fullPath) ?? string.Empty;
        var currentPath = rootPath;
        var relativePath = fullPath[rootPath.Length..];

        foreach (var segment in relativePath.Split(
                     [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            currentPath = Path.Combine(currentPath, segment);
            if (IsReparsePoint(currentPath))
            {
                return true;
            }
        }

        return false;
    }

    private static void EnsureExistingPathChainIsSafe(string runtimeRootPath, string path)
    {
        var relativePath = Path.GetRelativePath(runtimeRootPath, path);
        var currentPath = runtimeRootPath;

        foreach (var segment in relativePath.Split(
                     [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            currentPath = Path.Combine(currentPath, segment);
            if (TryGetAttributes(currentPath) is null)
            {
                return;
            }

            EnsureExistingPathIsSafe(currentPath);
        }
    }

    private static FileAttributes GetAttributesOrThrow(string path)
    {
        try
        {
            return File.GetAttributes(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new RuntimeFilesException(
                RuntimeAvailabilityStatus.UnsafePath,
                "Runtime path attributes could not be read safely.",
                exception);
        }
    }

    private static FileAttributes? TryGetAttributes(string path)
    {
        try
        {
            return File.GetAttributes(path);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new RuntimeFilesException(
                RuntimeAvailabilityStatus.UnsafePath,
                "Runtime path attributes could not be read safely.",
                exception);
        }
    }
}
