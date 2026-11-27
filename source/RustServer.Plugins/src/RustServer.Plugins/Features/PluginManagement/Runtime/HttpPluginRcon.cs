using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using RustServer.Plugins.Features.PluginManagement.RemoteServices;

namespace RustServer.Plugins.Features.PluginManagement.Runtime;

/// <summary>HTTP/JSON transcoding adapter for the existing RCON gRPC service.</summary>
public sealed class HttpPluginRcon(
    HttpClient client,
    IOptions<PluginRemoteEndpointOptions> endpoints,
    ILogger<HttpPluginRcon> logger) : IPluginRcon
{
    public async Task<string> ExecuteAsync(string command, CancellationToken cancellationToken)
    {
        var path = endpoints.Value.RconExecutePath;
        try
        {
            logger.LogDebug("Sending Oxide command to RCON endpoint {Endpoint}", path);
            using var response = await client.PostAsJsonAsync(path, new { command }, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "RCON endpoint {Endpoint} rejected an Oxide command with HTTP {StatusCode}",
                    path, (int)response.StatusCode);
                throw new PluginRconException(
                    $"RustServer.Rcon rejected the command (HTTP {(int)response.StatusCode}).");
            }

            using var json = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken);
            if (json is null || !json.RootElement.TryGetProperty("response", out var output) ||
                output.ValueKind != JsonValueKind.String)
            {
                throw new PluginRconException("RustServer.Rcon returned an invalid response.");
            }

            return output.GetString() ?? string.Empty;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (PluginRconException exception)
        {
            logger.LogWarning(exception, "RCON command failed at {Endpoint}", path);
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or
            JsonException or NotSupportedException)
        {
            logger.LogError(exception, "RCON endpoint {Endpoint} is unavailable or returned invalid data", path);
            throw new PluginRconException("RustServer.Rcon is unavailable.", exception);
        }
    }
}
