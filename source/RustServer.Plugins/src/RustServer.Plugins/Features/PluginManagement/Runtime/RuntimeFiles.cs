using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;
using RustServer.Plugins.Features.PluginManagement.Models.Git;

namespace RustServer.Plugins.Features.PluginManagement.Runtime;

public sealed partial class RuntimeFiles : IRuntimeFiles, IPluginRuntimeFiles
{
    private readonly string serverRootPath;
    private readonly ManagedFileMapping mapping;
    private readonly ILogger<RuntimeFiles> logger;

    public RuntimeFiles(
        IOptions<RuntimeOptions> options,
        ManagedFileMapping mapping,
        ILogger<RuntimeFiles>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        this.mapping = mapping ?? throw new ArgumentNullException(nameof(mapping));
        serverRootPath = options.Value.ServerRootPath;
        this.logger = logger ?? NullLogger<RuntimeFiles>.Instance;
    }

    public Task<RuntimeAvailability> GetAvailabilityAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(GetAvailability());
    }

    public Task<IReadOnlyList<ManagedFile>> ListAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var runtimeRootPath = GetAvailableRuntimeRootPath();
        var files = new List<ManagedFile>();

        CollectDirectoryFiles(runtimeRootPath, "plugins", recursive: false, files);
        CollectDirectoryFiles(runtimeRootPath, "config", recursive: true, files);
        CollectDirectoryFiles(runtimeRootPath, "data", recursive: true, files);
        CollectDirectoryFiles(runtimeRootPath, "lang", recursive: true, files);
        CollectDirectoryFiles(runtimeRootPath, "discord", recursive: true, files);
        CollectRootFile(runtimeRootPath, "oxide.config.json", files);
        CollectRootFile(runtimeRootPath, "discord.config.json", files);

        // Never let two physical variants collapse into an arbitrary logical entry.
        var collision = files
            .Where(file => file.Repository == RepositoryId.Plugins)
            .GroupBy(file => file.RuntimeRelativePath, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (collision is not null)
        {
            logger.LogWarning("Ambiguous plugin physical placement during Runtime scan. Path={Path}", collision.Key);
            throw new PluginFileConflictException(collision.Key);
        }

        return Task.FromResult<IReadOnlyList<ManagedFile>>(
            files.OrderBy(file => file.RuntimeRelativePath, StringComparer.Ordinal).ToArray());
    }

    public async Task<byte[]> ReadAsync(ManagedFile file, CancellationToken cancellationToken)
    {
        try
        {
            var filePath = ResolvePhysicalPath(file, allowMissing: false);
            EnsureExistingFileIsSafe(filePath);
            return await File.ReadAllBytesAsync(filePath, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogError(exception, "Runtime file read failed. Path={Path}", file.RuntimeRelativePath);
            throw;
        }
    }

    public Task WriteAsync(
        ManagedFile file,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken) =>
        WritePhysicalAsync(ResolvePhysicalPath(file, allowMissing: true), content, cancellationToken);

    public Task DeleteAsync(ManagedFile file, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var filePath = ResolvePhysicalPath(file, allowMissing: true);
            EnsureTargetIsNotUnsafe(filePath);
            if (TryGetAttributes(filePath) is not null)
            {
                File.Delete(filePath);
                logger.LogInformation("Deleted Runtime file. Path={Path}", file.RuntimeRelativePath);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogError(exception, "Runtime file delete failed. Path={Path}", file.RuntimeRelativePath);
            throw;
        }

        return Task.CompletedTask;
    }

    private async Task WritePhysicalAsync(
        string filePath, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var parentDirectoryPath = Path.GetDirectoryName(filePath) ??
            throw new RuntimeFilesException(
                RuntimeAvailabilityStatus.UnsafePath,
                "Managed file path does not have a parent directory.");
        EnsureSafeParentDirectory(parentDirectoryPath);
        EnsureTargetIsNotUnsafe(filePath);

        var temporaryFilePath = Path.Combine(
            parentDirectoryPath,
            $".{Path.GetFileName(filePath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllBytesAsync(temporaryFilePath, content, cancellationToken);
            EnsureSafeParentDirectory(parentDirectoryPath);
            EnsureTargetIsNotUnsafe(filePath);
            EnsurePluginPlacementHasNotChanged(filePath);
            File.Move(temporaryFilePath, filePath, overwrite: true);
            logger.LogDebug("Wrote Runtime file. FileName={FileName}, Bytes={Bytes}", Path.GetFileName(filePath), content.Length);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogError(exception, "Runtime file write failed. FileName={FileName}", Path.GetFileName(filePath));
            throw;
        }
        finally
        {
            if (File.Exists(temporaryFilePath))
            {
                File.Delete(temporaryFilePath);
            }
        }
    }

    private void CollectDirectoryFiles(
        string runtimeRootPath,
        string directoryName,
        bool recursive,
        ICollection<ManagedFile> files)
    {
        var directoryPath = Path.Combine(runtimeRootPath, directoryName);
        if (!Directory.Exists(directoryPath))
        {
            return;
        }

        EnsureExistingPathIsSafe(directoryPath);
        CollectDirectoryFilesCore(directoryPath, directoryName, recursive, files);
    }

    private void CollectDirectoryFilesCore(
        string directoryPath,
        string runtimeRelativeDirectory,
        bool recursive,
        ICollection<ManagedFile> files)
    {
        foreach (var entryPath in Directory.EnumerateFileSystemEntries(directoryPath))
        {
            var attributes = GetAttributesOrThrow(entryPath);
            if (attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new RuntimeFilesException(
                    RuntimeAvailabilityStatus.UnsafePath,
                    "A managed Runtime path contains a symlink or reparse point.");
            }

            var entryName = Path.GetFileName(entryPath);
            var runtimeRelativePath = $"{runtimeRelativeDirectory}/{entryName}";

            if (attributes.HasFlag(FileAttributes.Directory))
            {
                if (recursive)
                {
                    CollectDirectoryFilesCore(entryPath, runtimeRelativePath, recursive: true, files);
                }

                continue;
            }

            var managedFile = mapping.FromRuntimePath(
                $"{ManagedFileMapping.ManagedRootDirectoryName}/{runtimeRelativePath}");
            if (managedFile is not null)
            {
                files.Add(managedFile);
            }
        }
    }

    private void CollectRootFile(string runtimeRootPath, string fileName, ICollection<ManagedFile> files)
    {
        var filePath = Path.Combine(runtimeRootPath, fileName);
        if (TryGetAttributes(filePath) is null)
        {
            return;
        }

        EnsureExistingFileIsSafe(filePath);
        var managedFile = mapping.FromRuntimePath($"{ManagedFileMapping.ManagedRootDirectoryName}/{fileName}");
        if (managedFile is not null)
        {
            files.Add(managedFile);
        }
    }

}
