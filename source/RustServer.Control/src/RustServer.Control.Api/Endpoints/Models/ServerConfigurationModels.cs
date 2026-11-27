using RustServer.Control.Domain.Servers;
using System.Text.Json.Serialization;

/// <summary>
/// Desired configuration owned by Control and configuration effective for the current Rust process. The values may differ until another Rust process is successfully started.
/// </summary>
public sealed record ServerConfigurationResponse(
    ServerConfiguration Desired,
    [property: JsonRequired] ServerConfiguration? Effective)
{
    public static ServerConfigurationResponse From(ServerConfigurationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new ServerConfigurationResponse(state.Desired, state.Effective);
    }
}

/// <summary>
/// Game-server settings requested for the next Rust process created by Control.
/// </summary>
public sealed record UpdateServerConfigurationRequest(
    [property: JsonRequired] string Hostname,
    [property: JsonRequired] string Description,
    [property: JsonRequired] int MaxPlayers,
    [property: JsonRequired] int TickRate,
    [property: JsonRequired] int SaveInterval,
    [property: JsonRequired] int Seed,
    [property: JsonRequired] int WorldSize);
