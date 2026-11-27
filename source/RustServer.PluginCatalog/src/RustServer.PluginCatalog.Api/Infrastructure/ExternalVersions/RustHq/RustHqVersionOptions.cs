namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.RustHq;

public sealed class RustHqVersionOptions
{
    public const string SectionName = "ExternalVersions:RustHq";

    public string BaseUrl { get; set; } = string.Empty;

    public string ProductPathPrefix { get; set; } = string.Empty;

    public string ManifestBaseUrl { get; set; } = string.Empty;

    public string ProductManifestPathTemplate { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; }

    public static bool IsValid(RustHqVersionOptions options) =>
        IsHttpsRoot(options.BaseUrl)
        && IsHttpsRoot(options.ManifestBaseUrl)
        && options.TimeoutSeconds is >= 1 and <= 300
        && options.ProductPathPrefix.StartsWith('/')
        && options.ProductPathPrefix.EndsWith('/')
        && !options.ProductPathPrefix.StartsWith("//", StringComparison.Ordinal)
        && options.ProductPathPrefix.Length > 2
        && options.ProductPathPrefix.Trim('/').All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '-' or '_')
        && options.ProductManifestPathTemplate.StartsWith('/')
        && !options.ProductManifestPathTemplate.StartsWith("//", StringComparison.Ordinal)
        && options.ProductManifestPathTemplate.Contains("{slug}", StringComparison.Ordinal)
        && options.ProductManifestPathTemplate.IndexOf("{slug}", StringComparison.Ordinal)
            == options.ProductManifestPathTemplate.LastIndexOf("{slug}", StringComparison.Ordinal)
        && options.ProductManifestPathTemplate.EndsWith(".json", StringComparison.Ordinal)
        && !options.ProductManifestPathTemplate.Contains("..", StringComparison.Ordinal)
        && options.ProductManifestPathTemplate.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '/' or '.' or '-' or '_' or '{' or '}');

    private static bool IsHttpsRoot(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.AbsolutePath == "/"
        && uri.UserInfo.Length == 0
        && uri.Query.Length == 0
        && uri.Fragment.Length == 0;
}
