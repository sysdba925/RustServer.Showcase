using System.Net;
using System.Net.Sockets;

public static class SnapshotsApplicationConfiguration
{
    public static SnapshotsStartupSettings Read(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var snapshotsUrl = RequireHttpUrl(configuration, "RUSTSERVER_SNAPSHOTS_URL");
        var snapshotsBindHost = RequireIpv4BindHost(configuration, "RUSTSERVER_SNAPSHOTS_BIND_HOST");
        var controlApiBaseUrl = RequireHttpUrl(configuration, "RUSTSERVER_CONTROL_URL");

        var snapshotOptions = configuration
            .GetSection(SnapshotOptions.SectionName)
            .Get<SnapshotOptions>() ?? new SnapshotOptions();

        var controlApiOptions = configuration
            .GetSection(ControlApiOptions.SectionName)
            .Get<ControlApiOptions>() ?? new ControlApiOptions();

        if (controlApiOptions.Timeout <= TimeSpan.Zero)
        {
            throw new InvalidOperationException("RustServerControlApi:Timeout must be greater than zero.");
        }

        return new SnapshotsStartupSettings(
            snapshotsUrl,
            snapshotsBindHost,
            snapshotOptions,
            new ControlApiOptions
            {
                BaseUrl = controlApiBaseUrl.AbsoluteUri,
                Timeout = controlApiOptions.Timeout
            });
    }

    private static string RequireIpv4BindHost(IConfiguration configuration, string key)
    {
        var value = configuration[key]?.Trim();

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"Configuration value '{key}' is required.");
        }

        if (!IPAddress.TryParse(value, out var address)
            || address.AddressFamily != AddressFamily.InterNetwork
            || address.ToString() != value)
        {
            throw new InvalidOperationException(
                $"Configuration value '{key}' must be a canonical IPv4 bind host.");
        }

        return value;
    }

    private static Uri RequireHttpUrl(IConfiguration configuration, string key)
    {
        var value = configuration[key];

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"Configuration value '{key}' is required.");
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.AbsolutePath != "/"
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new InvalidOperationException(
                $"Configuration value '{key}' must be an absolute HTTP or HTTPS URL without credentials, a path, query, or fragment.");
        }

        return uri;
    }
}

public sealed record SnapshotsStartupSettings(
    Uri SnapshotsUrl,
    string SnapshotsBindHost,
    SnapshotOptions SnapshotOptions,
    ControlApiOptions ControlApiOptions);
