namespace RustServer.Plugins.Features.PluginManagement.Commands.UploadPluginScript;

public sealed record UploadPluginScriptResult(
    bool Succeeded,
    string State,
    bool Changed = false,
    string? OperationId = null,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public static UploadPluginScriptResult Rejected(string code, string message, string state = "unknown") =>
        new(false, state, ErrorCode: code, ErrorMessage: message);
}
