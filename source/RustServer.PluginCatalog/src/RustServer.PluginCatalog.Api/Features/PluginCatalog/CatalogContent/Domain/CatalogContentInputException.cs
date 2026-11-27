namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

internal enum CatalogContentInputFailureKind
{
    Invalid,
    TooLarge,
    UnsupportedMediaType
}

internal sealed class CatalogContentInputException : Exception
{
    public CatalogContentInputException(CatalogContentInputFailureKind kind, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
    }

    public CatalogContentInputFailureKind Kind { get; }
}
