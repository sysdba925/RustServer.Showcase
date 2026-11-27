using RustServer.Plugins.Features.PluginManagement.Runtime;

namespace RustServer.Plugins.Features.PluginManagement.Commands.SetPluginState;

/// <summary>RCON command acceptance is not proof of Oxide's loaded state.</summary>
public sealed record SetPluginStateResult(
    PluginFileState State,
    string Rcon,
    string? OperationId = null,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    bool? CompensationSucceeded = null)
{
    public bool Succeeded => ErrorCode is null;
}
