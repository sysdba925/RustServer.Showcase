using RustServer.Control.Infrastructure.Permissions;
using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Api.Infrastructure;

internal sealed record ControlTopology(
    Uri AuthUrl,
    Uri ControlUrl,
    string ControlBindHost,
    Uri RconGrpcUrl,
    RustServerRconPort RconPort)
{
    public static ControlTopology Read(IConfiguration configuration)
    {
        var authUrl = AuthTopology.RequireUrl(configuration["RUSTSERVER_AUTH_URL"]);
        var controlUrl = RequireHttpUrl(configuration, "RUSTSERVER_CONTROL_URL");
        var controlBindHost = RequireIpv4BindHost(configuration, "RUSTSERVER_CONTROL_BIND_HOST");
        var rconGrpcUrl = RequireHttpUrl(configuration, "RUSTSERVER_RCON_GRPC_URL");
        var rconPort = new RustServerRconPort(RequireWebSocketUrl(configuration, "RUSTSERVER_RCON_URL").Port);

        return new ControlTopology(authUrl, controlUrl, controlBindHost, rconGrpcUrl, rconPort);
    }

    private static string RequireIpv4BindHost(IConfiguration configuration, string key)
    {
        var value = configuration[key]?.Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"Configuration value '{key}' is required.");
        }

        if (!System.Net.IPAddress.TryParse(value, out var address)
            || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork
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

    private static Uri RequireWebSocketUrl(IConfiguration configuration, string key)
    {
        var value = configuration[key];
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"Configuration value '{key}' is required.");
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != "ws"
            || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.AbsolutePath != "/"
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new InvalidOperationException(
                $"Configuration value '{key}' must be an absolute ws URL without credentials, a path, query, or fragment.");
        }

        return uri;
    }
}
