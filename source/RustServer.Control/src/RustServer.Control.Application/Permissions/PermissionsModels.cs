using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RustServer.Control.Application.Permissions;

public sealed record AuthPermissionUser(string UserId, string UserName, string? SteamId64, string Role);
public sealed record AuthPermissionsRoster(IReadOnlyList<AuthPermissionUser> Users);
public sealed record RustPermissionsSnapshot(
    IReadOnlyDictionary<string, string> Roles,
    IReadOnlyList<string> UnmanagedLines,
    string? OriginalContent,
    IReadOnlyList<string> Errors);

public sealed record PermissionEntry(
    string SteamId64, string? UserId, string? UserName,
    string? DesiredRole, string? CurrentRole, string Action);
public sealed record PermissionIssue(string Code, string Message, string? UserId, string? UserName);
public sealed record PermissionsPreview(
    string Status, string? PreviewVersion, int DesiredCount, int CurrentCount,
    IReadOnlyList<PermissionEntry> Entries, IReadOnlyList<PermissionIssue> Issues);
public sealed record ApplyPermissionsResult(int Added, int Removed, int Updated, int Unchanged);

public interface IAuthPermissionsSource
{
    Task<AuthPermissionsRoster> ReadAsync(CancellationToken cancellationToken);
}
public interface IRustPermissionsStore
{
    Task<RustPermissionsSnapshot> ReadAsync(CancellationToken cancellationToken);
    Task WriteAsync(RustPermissionsSnapshot expected, IReadOnlyDictionary<string, string> desired,
        CancellationToken cancellationToken);
}

public sealed class PermissionsException(string code, int statusCode, string safeMessage, Exception? inner = null)
    : Exception(safeMessage, inner)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public static class PermissionsPreviewBuilder
{
    public static PermissionsPreview Create(AuthPermissionsRoster roster, RustPermissionsSnapshot current)
    {
        var issues = new List<PermissionIssue>();
        var desired = new Dictionary<string, (string Role, string UserId, string UserName)>(StringComparer.Ordinal);
        var owners = 0;

        foreach (var user in roster.Users.OrderBy(u => u.UserId, StringComparer.Ordinal))
        {
            var role = user.Role switch
            {
                "Admin" => "owner",
                "Moderator" => "moderator",
                _ => throw new PermissionsException("invalidAuthResponse", 502, "Auth returned an invalid privileged role.")
            };
            if (role == "owner") owners++;
            if (string.IsNullOrWhiteSpace(user.SteamId64) || !ValidSteamId(user.SteamId64))
            {
                issues.Add(new PermissionIssue("missingSteamId",
                    "A privileged Auth user has no valid linked SteamID64.", user.UserId, user.UserName));
                continue;
            }
            if (!desired.TryAdd(user.SteamId64, (role, user.UserId, user.UserName)))
            {
                issues.Add(new PermissionIssue("duplicateSteamId",
                    "Multiple privileged Auth identities use the same SteamID64.", user.UserId, user.UserName));
            }
        }

        if (owners == 0)
            issues.Add(new PermissionIssue("noOwner", "Auth must contain at least one privileged Admin owner.", null, null));

        foreach (var error in current.Errors)
            issues.Add(new PermissionIssue("invalidRustConfig", error, null, null));

        var entries = desired.Keys.Concat(current.Roles.Keys).Distinct(StringComparer.Ordinal)
            .OrderBy(id => id, StringComparer.Ordinal)
            .Select(id =>
            {
                var hasDesired = desired.TryGetValue(id, out var target);
                var hasCurrent = current.Roles.TryGetValue(id, out var existing);
                var desiredRole = hasDesired ? target.Role : null;
                var action = desiredRole == existing ? "none" :
                    !hasCurrent ? "add" : !hasDesired ? "remove" : "update";
                return new PermissionEntry(id,
                    hasDesired ? target.UserId : null,
                    hasDesired ? target.UserName : null,
                    desiredRole, existing, action);
            }).ToArray();

        var blocked = issues.Count > 0;
        var version = blocked ? null : CalculateVersion(roster, current);
        return new PermissionsPreview(blocked ? "blocked" :
            entries.All(entry => entry.Action == "none") ? "inSync" : "changesPending",
            version, desired.Count, current.Roles.Count, entries, issues);
    }

    public static bool ValidSteamId(string? id) =>
        id is { Length: 17 } &&
        id.All(char.IsAsciiDigit) &&
        ulong.TryParse(id, out var parsed) &&
        parsed >= 76561197960265728UL;

    private static string CalculateVersion(AuthPermissionsRoster roster, RustPermissionsSnapshot current)
    {
        // Explicit ordered tuples make the token independent of dictionary iteration order.
        var normalized = JsonSerializer.Serialize(new
        {
            desired = roster.Users.OrderBy(u => u.UserId, StringComparer.Ordinal)
                .Select(u => new { u.UserId, u.UserName, u.SteamId64, u.Role }).ToArray(),
            actual = current.Roles.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new { steamId64 = pair.Key, role = pair.Value }).ToArray()
        });
        return "v1:" + Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();
    }
}
