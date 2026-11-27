namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.RogueDepot;

public sealed class RogueDepotVersionOptions
{
    public const string SectionName = "ExternalVersions:RogueDepot";

    public string BaseUrl { get; set; } = string.Empty;

    public string ListingPathPrefix { get; set; } = string.Empty;

    public string LookupPath { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; }

    public static bool IsValid(RogueDepotVersionOptions options) =>
        Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var baseUri)
        && baseUri.Scheme == Uri.UriSchemeHttps
        && baseUri.AbsolutePath == "/"
        && baseUri.UserInfo.Length == 0
        && baseUri.Query.Length == 0
        && baseUri.Fragment.Length == 0
        && options.TimeoutSeconds is >= 1 and <= 300
        && IsValidPath(options.ListingPathPrefix, mustEndWithSlash: true)
        && IsValidPath(options.LookupPath, mustEndWithSlash: false);

    private static bool IsValidPath(string value, bool mustEndWithSlash) =>
        value.StartsWith('/')
        && !value.StartsWith("//", StringComparison.Ordinal)
        && value.EndsWith('/') == mustEndWithSlash
        && value.Trim('/').Length > 0
        && !value.Contains("..", StringComparison.Ordinal)
        && value.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '/' or '-' or '_');
}
