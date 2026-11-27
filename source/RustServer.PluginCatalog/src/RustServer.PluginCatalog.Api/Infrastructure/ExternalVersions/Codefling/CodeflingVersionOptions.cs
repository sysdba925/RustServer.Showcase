namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.Codefling;

public sealed class CodeflingVersionOptions
{
    public const string SectionName = "ExternalVersions:Codefling";

    public string BaseUrl { get; set; } = string.Empty;

    public string DatabasePath { get; set; } = string.Empty;

    public Dictionary<string, string> Categories { get; set; } = new(StringComparer.Ordinal);

    public int TimeoutSeconds { get; set; }

    public static bool IsValid(CodeflingVersionOptions options) =>
        Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.AbsolutePath == "/"
        && uri.UserInfo.Length == 0
        && uri.Query.Length == 0
        && uri.Fragment.Length == 0
        && options.TimeoutSeconds is >= 1 and <= 300
        && options.DatabasePath.StartsWith('/')
        && options.DatabasePath.EndsWith('/')
        && !options.DatabasePath.StartsWith("//", StringComparison.Ordinal)
        && !options.DatabasePath.Contains("..", StringComparison.Ordinal)
        && options.DatabasePath.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '/' or '-' or '_')
        && options.Categories is { Count: > 0 }
        && options.Categories.All(category =>
            category.Key.Length > 0
            && category.Key.All(character => character is >= 'a' and <= 'z')
            && category.Value.Length > 0
            && category.Value.All(character => character is >= '0' and <= '9'));
}
