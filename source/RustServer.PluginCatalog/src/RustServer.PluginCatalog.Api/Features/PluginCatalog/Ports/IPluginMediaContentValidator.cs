namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;

public enum PluginMediaImageFormat
{
    Png,
    Jpeg,
    Gif,
    WebP
}

public enum PluginMediaContentValidationFailureKind
{
    UnsupportedMediaType,
    InvalidImage,
    Unavailable
}

public sealed class PluginMediaContentValidationException : Exception
{
    public PluginMediaContentValidationException(
        PluginMediaContentValidationFailureKind kind,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
    }

    public PluginMediaContentValidationFailureKind Kind { get; }
}

public sealed class ValidatedPluginMediaContent
{
    public ValidatedPluginMediaContent(
        PluginMediaImageFormat format,
        string extension,
        string contentType)
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            throw new ArgumentException("Extension must not be empty.", nameof(extension));
        }

        if (string.IsNullOrWhiteSpace(contentType))
        {
            throw new ArgumentException("Content type must not be empty.", nameof(contentType));
        }

        Format = format;
        Extension = extension;
        ContentType = contentType;
    }

    public PluginMediaImageFormat Format { get; }

    public string Extension { get; }

    public string ContentType { get; }
}

public interface IPluginMediaContentValidator
{
    ValidatedPluginMediaContent Validate(Stream content, CancellationToken cancellationToken);
}
