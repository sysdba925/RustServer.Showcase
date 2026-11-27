using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Ports;

namespace RustServer.PluginCatalog.Api.Infrastructure.MediaStorage.Local;

internal sealed class LocalCatalogWipeMediaStorage(IOptions<MediaStorageOptions> options) : ICatalogWipeMediaStorage
{
    private readonly IOptions<MediaStorageOptions> _options = options;

    public Task ValidateAsync(CancellationToken cancellationToken)
    {
        var paths = ResolveStorageRoots();
        ValidateTree(paths.Media, required: true, cancellationToken);
        ValidateTree(paths.Abandoned, required: false, cancellationToken);
        CheckWritable(paths.Media);
        if (Directory.Exists(paths.Abandoned))
        {
            CheckWritable(paths.Abandoned);
        }

        return Task.CompletedTask;
    }

    public Task ClearAsync(CancellationToken cancellationToken)
    {
        // Revalidate before cleanup even if the handler already performed the preflight.
        var paths = ResolveStorageRoots();
        ValidateTree(paths.Media, required: true, cancellationToken);
        ValidateTree(paths.Abandoned, required: false, cancellationToken);
        ClearContents(paths.Media, cancellationToken);
        if (Directory.Exists(paths.Abandoned))
        {
            ClearContents(paths.Abandoned, cancellationToken);
        }

        return Task.CompletedTask;
    }

    private (string Media, string Abandoned) ResolveStorageRoots()
    {
        var settings = _options.Value;
        if (!string.Equals(settings.Provider, "Local", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(settings.RootPath))
        {
            throw new IOException("Catalog media root is not configured for Local storage.");
        }

        var media = Path.TrimEndingDirectorySeparator(Path.GetFullPath(settings.RootPath));
        var directory = new DirectoryInfo(media);
        if (!string.Equals(directory.Name, "media", StringComparison.OrdinalIgnoreCase)
            || directory.Parent is null
            || !string.Equals(directory.Parent.Name, "plugin-catalog", StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("Wipe requires a dedicated media directory named 'media'.");
        }

        // The sibling is named explicitly, never taken from user input or a catalog record.
        var abandoned = Path.Combine(directory.Parent.FullName, "abandoned");
        ValidateAncestors(media);
        ValidateAncestors(abandoned);
        return (media, abandoned);
    }

    private static void ValidateAncestors(string path)
    {
        for (var current = new DirectoryInfo(path); current is not null; current = current.Parent)
        {
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("Catalog Wipe cannot traverse symbolic links or reparse points.");
            }
        }
    }

    private static void ValidateTree(string root, bool required, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(root))
        {
            if (required || File.Exists(root))
            {
                throw new IOException("Catalog Wipe storage root is unavailable or not a directory.");
            }

            return;
        }

        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();
            ValidateEntry(directory);
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
            {
                ValidateEntry(entry);
                if (Directory.Exists(entry))
                {
                    pending.Push(entry);
                }
            }
        }
    }

    private static void ClearContents(string root, CancellationToken cancellationToken)
    {
        var pending = new Stack<string>();
        var directories = new List<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();
            ValidateEntry(directory);

            foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                ValidateEntry(entry);
                if (Directory.Exists(entry))
                {
                    directories.Add(entry);
                    pending.Push(entry);
                }
                else
                {
                    File.Delete(entry);
                }
            }
        }

        // Children are discovered before their parents; reverse for empty-directory removal.
        for (var index = directories.Count - 1; index >= 0; index--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateEntry(directories[index]);
            Directory.Delete(directories[index], recursive: false);
        }
    }

    private static void CheckWritable(string directory)
    {
        // A failed permissions check must prevent the DB wipe instead of leaving
        // a half-completed cleanup on a sandboxed or read-only filesystem.
        var probePath = Path.Combine(directory, $".wipe-check-{Guid.NewGuid():N}.tmp");
        using var probe = new FileStream(
            probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 1, FileOptions.DeleteOnClose);
    }

    private static void ValidateEntry(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("Catalog Wipe refuses symbolic links and reparse points.");
        }
    }
}
