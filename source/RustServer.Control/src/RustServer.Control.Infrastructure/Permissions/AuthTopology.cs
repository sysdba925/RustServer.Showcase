using System.Text.RegularExpressions;

namespace RustServer.Control.Infrastructure.Permissions;

public static class AuthTopology
{
    public static Uri RequireUrl(string? value)
    {
        if (value is null || !Regex.IsMatch(value,
            @"\Ahttp://(127\.0\.0\.1|localhost|\[::1\]):[1-9][0-9]{0,4}/?\z") ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Port > 65535)
        {
            throw new InvalidOperationException(
                "RUSTSERVER_AUTH_URL is required: set an HTTP loopback URL with an explicit port (1-65535) in topology.env.");
        }

        return uri;
    }
}
