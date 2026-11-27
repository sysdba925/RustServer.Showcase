namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.LoneDesign;

public sealed class LoneDesignVersionOptions
{
    public const string SectionName = "ExternalVersions:LoneDesign";

    public string BaseUrl { get; set; } = string.Empty;

    public string ApiBaseUrl { get; set; } = string.Empty;

    public string PluginsPath { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; }

    public static bool IsValid(LoneDesignVersionOptions options) =>
        IsHttpsBaseUrl(options.BaseUrl)
        && IsHttpsBaseUrl(options.ApiBaseUrl)
        && options.PluginsPath == "plugins.json"
        && options.TimeoutSeconds is >= 1 and <= 300;

    private static bool IsHttpsBaseUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.AbsolutePath == "/"
        && uri.UserInfo.Length == 0
        && uri.Query.Length == 0
        && uri.Fragment.Length == 0;
}
