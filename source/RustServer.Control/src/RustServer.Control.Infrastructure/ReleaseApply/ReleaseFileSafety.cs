namespace RustServer.Control.Infrastructure.ReleaseApply;

/// <summary>Validates filesystem boundaries and performs shared, owner-safe Runtime writes.</summary>
public static class ReleaseFileSafety
{
    public static void RequirePlainDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            throw new DirectoryNotFoundException(
                $"Release Apply directory '{path}' does not exist or cannot be accessed.");
        }

        RejectLink(path);
    }

    public static void RejectLink(string path)
    {
        var attributes = File.GetAttributes(path);

        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException(
                $"Release Apply does not permit symbolic links or reparse points: '{path}'.");
        }
    }

    public static void RejectLinksRecursive(string root)
    {
        RequirePlainDirectory(root);

        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            var directory = pending.Pop();

            foreach (var path in Directory.EnumerateFileSystemEntries(directory))
            {
                RejectLink(path);

                if (Directory.Exists(path))
                {
                    pending.Push(path);
                }
            }
        }
    }

    public static void RequireDisjoint(string first, string second)
    {
        var firstPath = Path.GetFullPath(first);
        var secondPath = Path.GetFullPath(second);
        var firstPrefix = Path.TrimEndingDirectorySeparator(firstPath) + Path.DirectorySeparatorChar;
        var secondPrefix = Path.TrimEndingDirectorySeparator(secondPath) + Path.DirectorySeparatorChar;

        var overlap = firstPrefix.StartsWith(secondPrefix, StringComparison.Ordinal) ||
            secondPrefix.StartsWith(firstPrefix, StringComparison.Ordinal);

        if (overlap)
        {
            throw new InvalidDataException(
                $"Release Apply directories '{firstPath}' and '{secondPath}' must not overlap.");
        }
    }

    public static void CopyDirectory(string source, string destination, CancellationToken cancellationToken)
    {
        PrepareRuntimeDirectory(destination);

        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var relativePath = Path.GetRelativePath(source, directory);
            PrepareRuntimeDirectory(Path.Combine(destination, relativePath));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var relativePath = Path.GetRelativePath(source, file);
            CopyRuntimeFile(file, Path.Combine(destination, relativePath));
        }
    }

    public static void CopyRuntimeFile(string source, string destination, bool forceExecutable = false)
    {
        var directory = Path.GetDirectoryName(destination)!;
        PrepareRuntimeDirectory(directory);

        if (Directory.Exists(destination))
        {
            throw new InvalidDataException($"Runtime file target is a directory: '{destination}'.");
        }

        if (File.Exists(destination))
        {
            RejectLink(destination);
        }

        // Replacing the directory entry is permitted even if the old file is read-only
        // or belongs to a different UID; opening that inode for overwrite is not.
        var temporary = Path.Combine(directory, ".rustserver-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.Copy(source, temporary);

            if (!OperatingSystem.IsWindows())
            {
                var sourceMode = File.GetUnixFileMode(source);
                var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite |
                    UnixFileMode.GroupRead | UnixFileMode.GroupWrite;
                mode |= sourceMode & (UnixFileMode.UserExecute |
                    UnixFileMode.GroupExecute | UnixFileMode.OtherExecute | UnixFileMode.OtherRead);

                if (forceExecutable)
                {
                    mode |= UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
                }

                // Group write keeps inherited named-user ACL entries effective through the mask.
                File.SetUnixFileMode(temporary, mode);
            }

            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    internal static void PrepareRuntimeDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            RejectLink(path);
            return;
        }

        // Explicitly set permissions on new directories only. Existing directories can
        // belong to another UID and must retain their existing, legitimate ACLs.
        var missing = new Stack<string>();
        var current = path;
        while (!Directory.Exists(current))
        {
            missing.Push(current);
            current = Path.GetDirectoryName(current)
                ?? throw new InvalidDataException($"Invalid Runtime directory: '{path}'.");
        }

        RejectLink(current);

        while (missing.Count > 0)
        {
            var directory = missing.Pop();
            Directory.CreateDirectory(directory);

            if (!OperatingSystem.IsWindows())
            {
                var mode = File.GetUnixFileMode(directory);
                File.SetUnixFileMode(directory, mode |
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute);
            }
        }
    }
}
