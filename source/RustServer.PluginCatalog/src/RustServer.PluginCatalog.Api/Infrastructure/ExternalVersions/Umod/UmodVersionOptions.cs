namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.Umod;

public sealed class UmodVersionOptions
{
    public const string SectionName = "ExternalVersions:Umod";

    public string BaseUrl { get; set; } = string.Empty;

    public string SourcePathPrefix { get; set; } = string.Empty;

    public string LatestVersionPathTemplate { get; set; } = string.Empty;

    public string ExtensionSourcePathPrefix { get; set; } = "/extensions/";

    public string ExtensionLatestVersionPathTemplate { get; set; } = "extensions/{slug}/latest.json";

    public int TimeoutSeconds { get; set; }

    public static bool IsValid(UmodVersionOptions options) =>
        Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri)
        && options.TimeoutSeconds is >= 1 and <= 300
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.AbsolutePath == "/"
        && uri.UserInfo.Length == 0
        && uri.Query.Length == 0
        && uri.Fragment.Length == 0
        && IsValidPathTemplate(options.SourcePathPrefix, options.LatestVersionPathTemplate)
        && IsValidPathTemplate(options.ExtensionSourcePathPrefix, options.ExtensionLatestVersionPathTemplate)
        && !string.Equals(
            options.SourcePathPrefix,
            options.ExtensionSourcePathPrefix,
            StringComparison.Ordinal);

    private static bool IsValidPathTemplate(string sourcePathPrefix, string latestVersionPathTemplate) =>
        !string.IsNullOrWhiteSpace(sourcePathPrefix)
        && !string.IsNullOrWhiteSpace(latestVersionPathTemplate)
        && sourcePathPrefix.StartsWith('/')
        && sourcePathPrefix.EndsWith('/')
        && !sourcePathPrefix.Contains("..", StringComparison.Ordinal)
        && latestVersionPathTemplate.StartsWith(
            sourcePathPrefix.TrimStart('/'), StringComparison.Ordinal)
        && latestVersionPathTemplate.Contains("{slug}", StringComparison.Ordinal)
        && !latestVersionPathTemplate.StartsWith('/')
        && !latestVersionPathTemplate.Contains("..", StringComparison.Ordinal);
}
