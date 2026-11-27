using RustServer.Plugins.Features.PluginManagement.Models.Git;

namespace RustServer.Plugins.Features.PluginManagement.Runtime;

public sealed partial class RuntimeFiles
{
    public Task<IReadOnlyList<RuntimePluginFile>> ListPluginsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var runtimeRoot = GetAvailableRuntimeRootPath();
        var directory = Path.Combine(runtimeRoot, "plugins");
        if (!Directory.Exists(directory))
        {
            return Task.FromResult<IReadOnlyList<RuntimePluginFile>>([]);
        }

        EnsureExistingPathIsSafe(directory);
        var matches = EnumeratePluginFiles(directory, cancellationToken);

        var result = matches
            .GroupBy(item => item.File.RuntimeRelativePath, StringComparer.OrdinalIgnoreCase)
            .Select(group => new RuntimePluginFile(
                group.First().File,
                group.Count() > 1
                    ? PluginFileState.Conflict
                    : group.First().Disabled ? PluginFileState.Disabled : PluginFileState.Enabled))
            .OrderBy(item => item.File.RuntimeRelativePath, StringComparer.Ordinal)
            .ToArray();
        return Task.FromResult<IReadOnlyList<RuntimePluginFile>>(result);
    }

    private List<(ManagedFile File, bool Disabled)> EnumeratePluginFiles(
        string directory, CancellationToken cancellationToken)
    {
        var files = new List<(ManagedFile, bool)>();
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var physicalName = Path.GetFileName(entry);
            var file = mapping.FromRuntimePath($"oxide/plugins/{physicalName}");
            if (file is null)
            {
                continue;
            }

            EnsureTargetIsNotUnsafe(entry);
            files.Add((file, physicalName.EndsWith(".cs.disabled", StringComparison.OrdinalIgnoreCase)));
        }

        return files;
    }

    public async Task<string?> GetInstalledVersionAsync(
        RuntimePluginFile plugin, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (plugin.State == PluginFileState.Conflict)
        {
            return null;
        }

        try
        {
            var resolved = ResolvePlugin(plugin.File);
            if (resolved.State == PluginFileState.Conflict || resolved.State == PluginFileState.Missing)
            {
                return null;
            }

            EnsureExistingFileIsSafe(resolved.Path);
            return await OxideInfoVersionReader.ReadAsync(resolved.Path, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or RuntimeFilesException or System.Text.DecoderFallbackException)
        {
            logger.LogWarning(exception, "Cannot read installed plugin version. Path={Path}", plugin.File.RuntimeRelativePath);
            return null;
        }
    }

    public Task<PluginFileState> GetPluginStateAsync(ManagedFile file, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequirePlugin(file);
        return Task.FromResult(ResolvePlugin(file).State);
    }

    public Task<PluginFileState> SetPluginEnabledAsync(
        ManagedFile file, bool enabled, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequirePlugin(file);
        var resolved = ResolvePlugin(file);
        if (resolved.State == PluginFileState.Conflict)
        {
            throw new PluginFileConflictException(file.RuntimeRelativePath);
        }

        if (resolved.State == PluginFileState.Missing)
        {
            throw new FileNotFoundException("The plugin is not installed.");
        }

        if ((resolved.State == PluginFileState.Enabled) == enabled)
        {
            return Task.FromResult(resolved.State);
        }

        // Same directory / filesystem, no overwrite; keep the original filename casing.
        var destination = enabled
            ? resolved.Path[..^".disabled".Length]
            : resolved.Path + ".disabled";
        EnsureTargetIsNotUnsafe(resolved.Path);
        EnsureTargetIsNotUnsafe(destination);
        try
        {
            File.Move(resolved.Path, destination, overwrite: false);
            logger.LogInformation(
                "Changed physical plugin placement. Path={Path}, Enabled={Enabled}, PhysicalName={PhysicalName}",
                file.RuntimeRelativePath, enabled, Path.GetFileName(destination));
            return Task.FromResult(enabled ? PluginFileState.Enabled : PluginFileState.Disabled);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogError(exception,
                "Plugin rename failed. Path={Path}, Enabled={Enabled}", file.RuntimeRelativePath, enabled);
            throw;
        }
    }

    public Task<RuntimeFilePlacement> GetPlacementAsync(ManagedFile file, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (file.Repository != RepositoryId.Plugins)
        {
            GetRecognizedFilePath(file);
            return Task.FromResult(RuntimeFilePlacement.Normal);
        }

        var state = ResolvePlugin(file).State;
        return Task.FromResult(state switch
        {
            PluginFileState.Enabled => RuntimeFilePlacement.Enabled,
            PluginFileState.Disabled => RuntimeFilePlacement.Disabled,
            PluginFileState.Conflict => throw new PluginFileConflictException(file.RuntimeRelativePath),
            _ => throw new FileNotFoundException("Cannot capture placement for a missing plugin.")
        });
    }

    public Task RestoreAsync(
        ManagedFile file,
        ReadOnlyMemory<byte> bytes,
        RuntimeFilePlacement placement,
        CancellationToken cancellationToken)
    {
        var logicalPath = GetRecognizedFilePath(file);
        if (file.Repository != RepositoryId.Plugins)
        {
            if (placement != RuntimeFilePlacement.Normal)
            {
                throw new ArgumentException("Config files must use their normal placement.", nameof(placement));
            }

            return WritePhysicalAsync(logicalPath, bytes, cancellationToken);
        }

        if (placement == RuntimeFilePlacement.Normal)
        {
            throw new ArgumentException("Plugin snapshot placement must be enabled or disabled.", nameof(placement));
        }

        var existing = ResolvePlugin(file);
        if (existing.State == PluginFileState.Conflict)
        {
            throw new PluginFileConflictException(file.RuntimeRelativePath);
        }

        var expected = placement == RuntimeFilePlacement.Disabled
            ? PluginFileState.Disabled : PluginFileState.Enabled;
        if (existing.State != PluginFileState.Missing && existing.State != expected)
        {
            throw new PluginFileConflictException(file.RuntimeRelativePath);
        }

        var target = existing.State == PluginFileState.Missing
            ? logicalPath + (placement == RuntimeFilePlacement.Disabled ? ".disabled" : "")
            : existing.Path;
        return WritePhysicalAsync(target, bytes, cancellationToken);
    }

    private string ResolvePhysicalPath(ManagedFile file, bool allowMissing)
    {
        var logicalPath = GetRecognizedFilePath(file);
        if (file.Repository != RepositoryId.Plugins)
        {
            return logicalPath;
        }

        var resolved = ResolvePlugin(file, logicalPath);
        return resolved.State switch
        {
            PluginFileState.Conflict => throw new PluginFileConflictException(file.RuntimeRelativePath),
            PluginFileState.Missing when !allowMissing =>
                throw new FileNotFoundException("The managed Runtime plugin does not exist."),
            PluginFileState.Missing => logicalPath,
            _ => resolved.Path
        };
    }

    private PluginResolution ResolvePlugin(ManagedFile file, string? knownLogicalPath = null)
    {
        var logicalPath = knownLogicalPath ?? GetRecognizedFilePath(file);
        var candidates = FindPluginVariants(logicalPath);

        if (candidates.Length > 1)
        {
            logger.LogWarning("Conflicting plugin file variants. Path={Path}, Variants={Variants}",
                file.RuntimeRelativePath, candidates.Length);
            return new PluginResolution(logicalPath, PluginFileState.Conflict);
        }

        if (candidates.Length == 0)
        {
            return new PluginResolution(logicalPath, PluginFileState.Missing);
        }

        var physicalPath = candidates[0];
        var disabled = Path.GetFileName(physicalPath)
            .EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
        return new PluginResolution(
            physicalPath, disabled ? PluginFileState.Disabled : PluginFileState.Enabled);
    }

    private string[] FindPluginVariants(string logicalPath)
    {
        EnsureTargetIsNotUnsafe(logicalPath);
        EnsureTargetIsNotUnsafe(logicalPath + ".disabled");

        var directory = Path.GetDirectoryName(logicalPath)!;
        if (!Directory.Exists(directory))
        {
            return [];
        }

        var name = Path.GetFileName(logicalPath);
        var variants = Directory.EnumerateFileSystemEntries(directory)
            .Where(path =>
            {
                var candidate = Path.GetFileName(path);
                return string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(candidate, name + ".disabled", StringComparison.OrdinalIgnoreCase);
            })
            .ToArray();

        foreach (var variant in variants)
        {
            EnsureTargetIsNotUnsafe(variant);
        }

        return variants;
    }

    private static void RequirePlugin(ManagedFile file)
    {
        if (file.Repository != RepositoryId.Plugins ||
            !file.RuntimeRelativePath.StartsWith("oxide/plugins/", StringComparison.Ordinal) ||
            !file.RuntimeRelativePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("A logical Oxide C# plugin file is required.", nameof(file));
        }
    }

    private void EnsurePluginPlacementHasNotChanged(string physicalTarget)
    {
        // Fail closed if an external process changed .cs/.cs.disabled while a
        // temporary write was in flight. Never accidentally activate a disabled script.
        var root = GetAvailableRuntimeRootPath();
        var relative = Path.GetRelativePath(root, physicalTarget)
            .Replace(Path.DirectorySeparatorChar, '/');
        var segments = relative.Split('/');
        if (segments.Length != 2 || segments[0] != "plugins")
        {
            return;
        }

        var file = mapping.FromRuntimePath($"oxide/{relative}");
        if (file is null)
        {
            return;
        }

        var current = ResolvePlugin(file);
        if (current.State == PluginFileState.Conflict ||
            (current.State != PluginFileState.Missing &&
             !string.Equals(current.Path, physicalTarget, StringComparison.Ordinal)))
        {
            throw new PluginFileConflictException(file.RuntimeRelativePath);
        }
    }

    private sealed record PluginResolution(string Path, PluginFileState State);

}
