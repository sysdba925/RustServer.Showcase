using System.Text.Json.Serialization;

namespace RustServer.Auth.Features.ServerPermissions;

public sealed record ServerPermissionsResponse(
    [property: JsonPropertyName("users")] IReadOnlyList<ServerPermissionsUser> Users);

public sealed record ServerPermissionsUser(
    [property: JsonPropertyName("userId")] string UserId,
    [property: JsonPropertyName("userName")] string? UserName,
    [property: JsonPropertyName("steamId64")] string? SteamId64,
    [property: JsonPropertyName("role")] string Role);
