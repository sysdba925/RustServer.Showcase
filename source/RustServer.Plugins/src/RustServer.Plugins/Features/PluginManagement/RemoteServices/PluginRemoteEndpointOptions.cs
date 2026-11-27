namespace RustServer.Plugins.Features.PluginManagement.RemoteServices;

/// <summary>
/// Relative paths are kept at the remote-service boundary, not in command handlers.
/// Service base URLs remain configured by RUSTSERVER_CONTROL_URL and
/// RUSTSERVER_RCON_GRPC_DOCUMENTATION_URL.
/// </summary>
public sealed class PluginRemoteEndpointOptions
{
    public const string SectionName = "PluginManagement:RemoteEndpoints";

    public string ControlStatusPath { get; set; } = "api/server/status";

    public string RconExecutePath { get; set; } = "v1/rcon:execute";
}
