using ImageMagick;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;
using System.Buffers;

namespace RustServer.PluginCatalog.Api.Infrastructure.MediaStorage.Local;

public sealed class LocalPluginMediaStorage : IPluginMediaStorage
{
    private const string ThumbnailFileName = "thumbnail.webp";
    private const int BufferSize = 80 * 1024;
    private readonly IOptions<MediaStorageOptions> options;
    private readonly IPluginMediaContentValidator contentValidator;

    public LocalPluginMediaStorage(
        IOptions<MediaStorageOptions> options,
        IPluginMediaContentValidator contentValidator)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        this.contentValidator = contentValidator ?? throw new ArgumentNullException(nameof(contentValidator));
    }

    public async Task<StoredPluginMedia> SaveAsync(
        PluginMediaStorageWriteRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Content);

        var configuration = GetValidatedOptions();
        string? uploadTempPath = null;
        string? thumbnailTempPath = null;
        try
        {
            var rootPath = GetRootPath(configuration, create: true);
            uploadTempPath = await CopyToTemporaryFileAsync(
                request.Content,
                rootPath,
                configuration.MaxUploadBytes,
                cancellationToken);

            var format = ValidateMediaContent(uploadTempPath, cancellationToken);
            var storageKey = $"{request.PluginId:D}/{request.MediaId:D}/original.{format.Extension}";
            var mediaDirectory = GetMediaDirectory(rootPath, storageKey, create: true);
            var originalPath = GetFilePath(rootPath, storageKey, createDirectory: true);
            var thumbnailPath = Path.Combine(mediaDirectory, ThumbnailFileName);

            thumbnailTempPath = Path.Combine(mediaDirectory, $".thumbnail-{Guid.NewGuid():N}.tmp");
            CreateThumbnail(uploadTempPath, thumbnailTempPath, format.Format, configuration);

            File.Move(uploadTempPath, originalPath, overwrite: false);
            uploadTempPath = null;

            try
            {
                File.Move(thumbnailTempPath, thumbnailPath, overwrite: false);
                thumbnailTempPath = null;
            }
            catch
            {
                TryDeleteFile(originalPath);
                throw;
            }

            return new StoredPluginMedia(storageKey, format.ContentType);
        }
        catch (PluginMediaStorageException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (IOException exception)
        {
            throw Unavailable(exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw Unavailable(exception);
        }
        finally
        {
            if (uploadTempPath is not null)
            {
                TryDeleteFile(uploadTempPath);
            }

            if (thumbnailTempPath is not null)
            {
                TryDeleteFile(thumbnailTempPath);
            }
        }
    }

    public Task<PluginMediaContent?> OpenReadAsync(
        string storageKey,
        PluginMediaStorageVariant variant,
        string originalContentType,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var configuration = GetValidatedOptions();
            var rootPath = GetRootPath(configuration, create: false);
            var originalPath = GetFilePath(rootPath, storageKey, createDirectory: false);
            var filePath = variant == PluginMediaStorageVariant.Thumbnail
                ? Path.Combine(Path.GetDirectoryName(originalPath)!, ThumbnailFileName)
                : originalPath;

            if (!File.Exists(filePath))
            {
                return Task.FromResult<PluginMediaContent?>(null);
            }

            var stream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            return Task.FromResult<PluginMediaContent?>(new PluginMediaContent(
                stream,
                variant == PluginMediaStorageVariant.Thumbnail ? "image/webp" : originalContentType));
        }
        catch (PluginMediaStorageException)
        {
            throw;
        }
        catch (IOException exception)
        {
            throw Unavailable(exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw Unavailable(exception);
        }
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var configuration = GetValidatedOptions();
            var rootPath = GetRootPath(configuration, create: false);
            var originalPath = GetFilePath(rootPath, storageKey, createDirectory: false);
            var mediaDirectory = Path.GetDirectoryName(originalPath)!;

            if (File.Exists(originalPath))
            {
                File.Delete(originalPath);
            }

            var thumbnailPath = Path.Combine(mediaDirectory, ThumbnailFileName);
            if (File.Exists(thumbnailPath))
            {
                File.Delete(thumbnailPath);
            }

            if (Directory.Exists(mediaDirectory))
            {
                EnsureNoReparsePoint(mediaDirectory);
                Directory.Delete(mediaDirectory, recursive: false);
            }

            return Task.CompletedTask;
        }
        catch (PluginMediaStorageException)
        {
            throw;
        }
        catch (IOException exception)
        {
            throw Unavailable(exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw Unavailable(exception);
        }
    }

    private static async Task<string> CopyToTemporaryFileAsync(
        Stream source,
        string rootPath,
        long maxUploadBytes,
        CancellationToken cancellationToken)
    {
        var tempDirectory = EnsureDirectory(rootPath, [".tmp"]);
        var tempPath = Path.Combine(tempDirectory, $"{Guid.NewGuid():N}.tmp");
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            await using var target = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            long written = 0;
            while (true)
            {
                var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
                if (read == 0)
                {
                    break;
                }

                if (written > maxUploadBytes - read)
                {
                    throw new PluginMediaStorageException(
                        PluginMediaStorageFailureKind.UploadTooLarge,
                        "The uploaded file exceeds the configured media size limit.");
                }

                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                written += read;
            }

            await target.FlushAsync(cancellationToken);
            return tempPath;
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private ValidatedPluginMediaContent ValidateMediaContent(string filePath, CancellationToken cancellationToken)
    {
        using var content = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            BufferSize,
            FileOptions.SequentialScan);

        try
        {
            return contentValidator.Validate(content, cancellationToken);
        }
        catch (PluginMediaContentValidationException exception)
        {
            throw new PluginMediaStorageException(
                exception.Kind switch
                {
                    PluginMediaContentValidationFailureKind.UnsupportedMediaType => PluginMediaStorageFailureKind.UnsupportedMediaType,
                    PluginMediaContentValidationFailureKind.InvalidImage => PluginMediaStorageFailureKind.InvalidImage,
                    _ => PluginMediaStorageFailureKind.Unavailable
                },
                exception.Message,
                exception);
        }
    }

    private static void CreateThumbnail(
        string originalPath,
        string thumbnailPath,
        PluginMediaImageFormat format,
        MediaStorageOptions options)
    {
        try
        {
            var settings = new MagickReadSettings { Format = ToMagickFormat(format) };
            using var images = new MagickImageCollection();
            images.Read(originalPath, settings);
            LocalPluginMediaContentValidator.ValidateImageLimits(images, options);

            using var thumbnail = images[0].Clone();
            thumbnail.AutoOrient();
            thumbnail.Resize(new MagickGeometry(options.ThumbnailMaxDimension, options.ThumbnailMaxDimension)
            {
                Greater = true
            });
            thumbnail.Strip();
            thumbnail.Format = MagickFormat.WebP;
            thumbnail.Quality = 80;
            thumbnail.Write(thumbnailPath);
        }
        catch (PluginMediaStorageException)
        {
            throw;
        }
        catch (PluginMediaContentValidationException exception)
        {
            throw new PluginMediaStorageException(
                PluginMediaStorageFailureKind.InvalidImage,
                exception.Message,
                exception);
        }
        catch (MagickException exception)
        {
            throw new PluginMediaStorageException(
                PluginMediaStorageFailureKind.InvalidImage,
                "The uploaded file could not be decoded as the claimed image format.",
                exception);
        }
        catch (OverflowException exception)
        {
            throw new PluginMediaStorageException(
                PluginMediaStorageFailureKind.InvalidImage,
                "The uploaded image dimensions are invalid.",
                exception);
        }
    }

    private static MagickFormat ToMagickFormat(PluginMediaImageFormat format) => format switch
    {
        PluginMediaImageFormat.Png => MagickFormat.Png,
        PluginMediaImageFormat.Jpeg => MagickFormat.Jpeg,
        PluginMediaImageFormat.Gif => MagickFormat.Gif,
        PluginMediaImageFormat.WebP => MagickFormat.WebP,
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    private MediaStorageOptions GetValidatedOptions()
    {
        var value = options.Value;
        if (!string.Equals(value.Provider, "Local", StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(value.RootPath)
            || value.MaxUploadBytes <= 0
            || value.MaxDecodedPixels == 0
            || value.MaxFrameCount <= 0
            || value.ThumbnailMaxDimension == 0)
        {
            throw new PluginMediaStorageException(
                PluginMediaStorageFailureKind.Unavailable,
                "Local media storage is not configured.");
        }

        return value;
    }

    private static string GetRootPath(MediaStorageOptions options, bool create)
    {
        var rootPath = Path.GetFullPath(options.RootPath!);
        if (create)
        {
            EnsureDirectory(rootPath, []);
        }
        else
        {
            EnsureNoReparsePointsToRoot(rootPath);
        }

        return rootPath;
    }

    private static string GetFilePath(string rootPath, string storageKey, bool createDirectory)
    {
        var segments = ValidateStorageKey(storageKey);
        var directorySegments = segments[..^1];
        var directory = createDirectory
            ? EnsureDirectory(rootPath, directorySegments)
            : GetExistingDirectory(rootPath, directorySegments);

        var path = Path.GetFullPath(Path.Combine([directory, segments[^1]]));
        if (!IsWithinRoot(rootPath, path))
        {
            throw new PluginMediaStorageException(
                PluginMediaStorageFailureKind.Unavailable,
                "The media storage key is not contained by the configured root.");
        }

        return path;
    }

    private static string GetMediaDirectory(string rootPath, string storageKey, bool create)
    {
        var segments = ValidateStorageKey(storageKey);
        return create
            ? EnsureDirectory(rootPath, segments[..^1])
            : GetExistingDirectory(rootPath, segments[..^1]);
    }

    private static string EnsureDirectory(string rootPath, IReadOnlyList<string> segments)
    {
        Directory.CreateDirectory(rootPath);
        EnsureNoReparsePointsToRoot(rootPath);

        var current = rootPath;
        foreach (var segment in segments)
        {
            current = Path.Combine(current, segment);
            Directory.CreateDirectory(current);
            EnsureNoReparsePoint(current);
        }

        return current;
    }

    private static string GetExistingDirectory(string rootPath, IReadOnlyList<string> segments)
    {
        EnsureNoReparsePointsToRoot(rootPath);

        var current = rootPath;
        foreach (var segment in segments)
        {
            current = Path.Combine(current, segment);
            if (Directory.Exists(current))
            {
                EnsureNoReparsePoint(current);
            }
        }

        return current;
    }

    private static void EnsureNoReparsePointsToRoot(string rootPath)
    {
        for (var current = new DirectoryInfo(rootPath); current is not null; current = current.Parent)
        {
            if (current.Exists)
            {
                EnsureNoReparsePoint(current.FullName);
            }
        }
    }

    private static void EnsureNoReparsePoint(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new PluginMediaStorageException(
                PluginMediaStorageFailureKind.Unavailable,
                "The configured media path contains a symbolic link or reparse point.");
        }
    }

    private static string[] ValidateStorageKey(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey)
            || Path.IsPathRooted(storageKey)
            || storageKey.StartsWith('/')
            || storageKey.StartsWith('\\')
            || storageKey.Contains('\\')
            || storageKey.Contains(':'))
        {
            throw new PluginMediaStorageException(
                PluginMediaStorageFailureKind.Unavailable,
                "The media storage key is invalid.");
        }

        var segments = storageKey.Split('/', StringSplitOptions.None);
        if (segments.Length < 3
            || segments.Any(segment => string.IsNullOrWhiteSpace(segment) || segment is "." or ".."))
        {
            throw new PluginMediaStorageException(
                PluginMediaStorageFailureKind.Unavailable,
                "The media storage key is invalid.");
        }

        return segments;
    }

    private static bool IsWithinRoot(string rootPath, string candidatePath)
    {
        var rootWithSeparator = rootPath.EndsWith(Path.DirectorySeparatorChar)
            ? rootPath
            : rootPath + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        return candidatePath.StartsWith(rootWithSeparator, comparison);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // A later cleanup pass can remove a temporary or orphaned file.
        }
        catch (UnauthorizedAccessException)
        {
            // A later cleanup pass can remove a temporary or orphaned file.
        }
    }

    private static PluginMediaStorageException Unavailable(Exception exception) =>
        new(PluginMediaStorageFailureKind.Unavailable, "The local media storage is unavailable.", exception);

}
