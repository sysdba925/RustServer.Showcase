using RustServer.Control.Application.Permissions;
using System.Net;
using System.Text.Json;

namespace RustServer.Control.Infrastructure.Permissions;

/// <summary>Auth destination supplied exclusively by platform topology.</summary>
public sealed class ServerPermissionsOptions
{
    public required string AuthBaseUrl { get; init; }
}

public sealed class AuthPermissionsHttpClient(
    HttpClient client, ServerPermissionsOptions options) : IAuthPermissionsSource
{
    public async Task<AuthPermissionsRoster> ReadAsync(CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(options.AuthBaseUrl, UriKind.Absolute, out var baseUri) ||
            baseUri.Scheme is not ("http" or "https") ||
            !string.IsNullOrEmpty(baseUri.UserInfo) ||
            baseUri.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(baseUri.Query) ||
            !string.IsNullOrEmpty(baseUri.Fragment))
        {
            throw new PermissionsException("authNotConfigured", 503,
                "Auth service URL is not configured correctly.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get,
            new Uri(baseUri, "/api/internal/server-permissions"));

        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ||
                response.StatusCode == HttpStatusCode.ServiceUnavailable)
            {
                throw new PermissionsException("authUnavailable", 503,
                    "Auth permissions endpoint is not available.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new PermissionsException("authUnavailable", 502,
                    "Auth did not return a complete permissions roster.");
            }

            const int maximumBytes = 1024 * 1024;
            if (response.Content.Headers.ContentLength > maximumBytes)
            {
                throw InvalidResponse();
            }

            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var memory = new MemoryStream();
            var buffer = new byte[8192];
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) != 0)
            {
                if (memory.Length + read > maximumBytes)
                {
                    throw InvalidResponse();
                }

                memory.Write(buffer, 0, read);
            }

            using var document = JsonDocument.Parse(memory.ToArray());
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("users", out var users) ||
                users.ValueKind != JsonValueKind.Array)
            {
                throw InvalidResponse();
            }

            var result = new List<AuthPermissionUser>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in users.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    throw InvalidResponse();
                }

                var userId = RequiredString(item, "userId");
                var userName = RequiredString(item, "userName", allowEmpty: true);
                var role = RequiredString(item, "role");
                if (role is not ("Admin" or "Moderator") || !seen.Add(userId))
                {
                    throw InvalidResponse();
                }

                if (!item.TryGetProperty("steamId64", out var steamValue))
                {
                    throw InvalidResponse();
                }

                var steamId = steamValue.ValueKind switch
                {
                    JsonValueKind.Null => null,
                    JsonValueKind.String => steamValue.GetString(),
                    _ => throw InvalidResponse()
                };
                result.Add(new AuthPermissionUser(userId, userName, steamId, role));
            }
            return new AuthPermissionsRoster(result);
        }
        catch (PermissionsException) { throw; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new PermissionsException("authUnavailable", 503,
                "Auth permissions request timed out.");
        }
        catch (HttpRequestException)
        {
            throw new PermissionsException("authUnavailable", 503,
                "Auth permissions service could not be reached.");
        }
        catch (JsonException)
        {
            throw InvalidResponse();
        }
    }

    private static string RequiredString(JsonElement obj, string property, bool allowEmpty = false)
    {
        if (!obj.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
        {
            throw InvalidResponse();
        }

        var text = value.GetString()!;
        if (!allowEmpty && string.IsNullOrWhiteSpace(text))
        {
            throw InvalidResponse();
        }

        return text;
    }

    private static PermissionsException InvalidResponse() =>
        new("invalidAuthResponse", 502, "Auth returned an incomplete or invalid permissions roster.");
}
