using System.Globalization;

namespace RustServer.Auth.Features.ServerPermissions;

public static class SteamId64
{
    public static string? Parse(string? key)
    {
        if (key is null) return null;
        foreach (string prefix in new[] { "https://steamcommunity.com/openid/id/", "http://steamcommunity.com/openid/id/" })
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
            {
                key = key[prefix.Length..];
                break;
            }
        }

        if (key.Length != 17 || key.Any(c => c < '0' || c > '9') ||
            !ulong.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id))
            return null;

        // Public universe, individual account, desktop instance, nonzero account ID.
        return (id >> 56) == 1 && ((id >> 52) & 15) == 1 &&
               ((id >> 32) & 0xfffff) == 1 && (id & uint.MaxValue) != 0
            ? key : null;
    }
}
