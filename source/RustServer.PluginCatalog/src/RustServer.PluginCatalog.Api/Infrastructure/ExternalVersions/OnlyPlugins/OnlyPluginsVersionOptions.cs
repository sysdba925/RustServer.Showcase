namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.OnlyPlugins;

public sealed class OnlyPluginsVersionOptions
{
    public const string SectionName = "ExternalVersions:OnlyPlugins";

    public string BaseUrl { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; }

    public static bool IsValid(OnlyPluginsVersionOptions options) =>
        Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var baseUri)
        && baseUri.Scheme == Uri.UriSchemeHttps
        && baseUri.AbsolutePath == "/"
        && baseUri.UserInfo.Length == 0
        && baseUri.IsDefaultPort
        && baseUri.Query.Length == 0
        && baseUri.Fragment.Length == 0
        && options.TimeoutSeconds is >= 1 and <= 300;
}
