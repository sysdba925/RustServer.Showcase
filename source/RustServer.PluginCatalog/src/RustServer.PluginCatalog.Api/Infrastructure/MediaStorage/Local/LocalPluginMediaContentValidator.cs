using ImageMagick;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;

namespace RustServer.PluginCatalog.Api.Infrastructure.MediaStorage.Local;

public sealed class LocalPluginMediaContentValidator : IPluginMediaContentValidator
{
    private readonly IOptions<MediaStorageOptions> options;

    public LocalPluginMediaContentValidator(IOptions<MediaStorageOptions> options)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public ValidatedPluginMediaContent Validate(Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        cancellationToken.ThrowIfCancellationRequested();

        if (!content.CanRead || !content.CanSeek)
        {
            throw new PluginMediaContentValidationException(
                PluginMediaContentValidationFailureKind.InvalidImage,
                "The media content must be readable from a seekable stream.");
        }

        var configuration = GetValidatedOptions();
        var format = DetectFormat(content);
        var initialPosition = content.Position;

        try
        {
            var settings = new MagickReadSettings { Format = ToMagickFormat(format.Format) };
            using var images = new MagickImageCollection();
            images.Ping(content, settings);
            ValidateImageLimits(images, configuration);

            content.Position = initialPosition;
            images.Read(content, settings);
            ValidateImageLimits(images, configuration);

            cancellationToken.ThrowIfCancellationRequested();
            return format;
        }
        catch (PluginMediaContentValidationException)
        {
            throw;
        }
        catch (MagickException exception)
        {
            throw new PluginMediaContentValidationException(
                PluginMediaContentValidationFailureKind.InvalidImage,
                "The media content could not be decoded as its claimed image format.",
                exception);
        }
        catch (OverflowException exception)
        {
            throw new PluginMediaContentValidationException(
                PluginMediaContentValidationFailureKind.InvalidImage,
                "The media image dimensions are invalid.",
                exception);
        }
    }

    internal static void ValidateImageLimits(MagickImageCollection images, MediaStorageOptions options)
    {
        if (images.Count == 0 || images.Count > options.MaxFrameCount)
        {
            throw new PluginMediaContentValidationException(
                PluginMediaContentValidationFailureKind.InvalidImage,
                "The media image exceeds the configured frame limit.");
        }

        ulong totalPixels = 0;
        foreach (var image in images)
        {
            totalPixels = checked(totalPixels + checked((ulong)image.Width * image.Height));
            if (totalPixels > options.MaxDecodedPixels)
            {
                throw new PluginMediaContentValidationException(
                    PluginMediaContentValidationFailureKind.InvalidImage,
                    "The media image exceeds the configured decoded pixel limit.");
            }
        }
    }

    private static ValidatedPluginMediaContent DetectFormat(Stream content)
    {
        var initialPosition = content.Position;
        try
        {
            var header = new byte[12];
            var length = 0;
            while (length < header.Length)
            {
                var read = content.Read(header, length, header.Length - length);
                if (read == 0)
                {
                    break;
                }

                length += read;
            }

            if (length >= 8
                && header.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
            {
                return new ValidatedPluginMediaContent(PluginMediaImageFormat.Png, "png", "image/png");
            }

            if (length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
            {
                return new ValidatedPluginMediaContent(PluginMediaImageFormat.Jpeg, "jpg", "image/jpeg");
            }

            if (length >= 6
                && (header.AsSpan(0, 6).SequenceEqual("GIF87a"u8)
                    || header.AsSpan(0, 6).SequenceEqual("GIF89a"u8)))
            {
                return new ValidatedPluginMediaContent(PluginMediaImageFormat.Gif, "gif", "image/gif");
            }

            if (length >= 12
                && header.AsSpan(0, 4).SequenceEqual("RIFF"u8)
                && header.AsSpan(8, 4).SequenceEqual("WEBP"u8))
            {
                return new ValidatedPluginMediaContent(PluginMediaImageFormat.WebP, "webp", "image/webp");
            }

            throw new PluginMediaContentValidationException(
                PluginMediaContentValidationFailureKind.UnsupportedMediaType,
                "The media content does not have a supported image signature.");
        }
        finally
        {
            content.Position = initialPosition;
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
            || value.MaxUploadBytes <= 0
            || value.MaxDecodedPixels == 0
            || value.MaxFrameCount <= 0
            || value.ThumbnailMaxDimension == 0)
        {
            throw new PluginMediaContentValidationException(
                PluginMediaContentValidationFailureKind.Unavailable,
                "Local media validation is not configured.");
        }

        return value;
    }
}
