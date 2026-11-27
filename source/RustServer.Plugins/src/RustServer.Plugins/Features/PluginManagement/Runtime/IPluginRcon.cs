namespace RustServer.Plugins.Features.PluginManagement.Runtime;

/// <summary>Sends console commands to the standalone RustServer.Rcon service.</summary>
public interface IPluginRcon
{
    Task<string> ExecuteAsync(string command, CancellationToken cancellationToken);
}

public sealed class PluginRconException(string message, Exception? innerException = null)
    : Exception(message, innerException);
