namespace RustServer.Control.Infrastructure.Servers;

public sealed class OxideUpdateOptions
{
    public const string SectionName = "OxideUpdate";

    public string OxideComposePath { get; init; } = string.Empty;

    public string ReleasesApiUrl { get; init; } = string.Empty;
    public string LinuxAssetName { get; init; } = string.Empty;
    public int MaxVersions { get; init; }
    public int RequestTimeoutSeconds { get; init; }
    public int DownloadTimeoutSeconds { get; init; }

    public void ValidateDownloadSettings()
    {
        ValidateVersionsSettings();
        if (DownloadTimeoutSeconds <= 0)
        {
            throw new ArgumentException("OxideUpdate:DownloadTimeoutSeconds must be positive.");
        }
    }

    public void ValidateVersionsSettings()
    {
        if (!Uri.TryCreate(ReleasesApiUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrWhiteSpace(LinuxAssetName) ||
            MaxVersions is < 1 or > 100 ||
            RequestTimeoutSeconds is < 1 or > 120)
        {
            throw new ArgumentException(
                "OxideUpdate requires an HTTPS ReleasesApiUrl, LinuxAssetName, " +
                "MaxVersions between 1 and 100 and RequestTimeoutSeconds between 1 and 120.");
        }
    }
}
