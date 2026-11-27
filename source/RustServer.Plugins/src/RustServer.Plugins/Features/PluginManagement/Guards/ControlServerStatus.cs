using Microsoft.Extensions.Options;
using RustServer.Plugins.Features.PluginManagement.RemoteServices;

namespace RustServer.Plugins.Features.PluginManagement.Guards;

/// <summary>Queries Control for the lifecycle status before a plugin state mutation.</summary>
public sealed class ControlServerStatus(
    HttpClient httpClient,
    IOptions<PluginRemoteEndpointOptions> endpoints,
    ILogger<ControlServerStatus> logger) : IServerStatus
{
    public async Task<ServerStatusSnapshot> GetAsync(CancellationToken cancellationToken)
    {
        var path = endpoints.Value.ControlStatusPath;
        try
        {
            using var response = await httpClient.GetAsync(path, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new ServerStatusUnavailableException(
                    $"RustServer.Control returned HTTP {(int)response.StatusCode}.");
            }

            var status = await response.Content.ReadFromJsonAsync<ControlServerStatusResponse>(cancellationToken);
            if (status is null)
            {
                throw new ServerStatusUnavailableException("RustServer.Control returned an empty status response.");
            }

            logger.LogDebug("Rust server status from {Endpoint}: Running={IsRunning}, Ready={IsReady}",
                path, status.IsRunning, status.IsReady);
            return new ServerStatusSnapshot(status.IsRunning, status.IsReady);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ServerStatusUnavailableException exception)
        {
            logger.LogWarning(exception, "Could not obtain Rust server status from {Endpoint}", path);
            throw;
        }
        catch (OperationCanceledException exception)
        {
            logger.LogWarning(exception, "Rust server status timed out at {Endpoint}", path);
            throw new ServerStatusUnavailableException("RustServer.Control server status timed out.", exception);
        }
        catch (Exception exception) when (exception is HttpRequestException or NotSupportedException or System.Text.Json.JsonException)
        {
            logger.LogError(exception, "Rust server status request failed at {Endpoint}", path);
            throw new ServerStatusUnavailableException("RustServer.Control server status is unavailable.", exception);
        }
    }

    private sealed record ControlServerStatusResponse(bool IsRunning, bool IsReady);
}
