namespace RustServer.Plugins.Features.PluginManagement.Commands.UploadPluginArchive;

public sealed record UploadPluginArchiveResult(
    bool Succeeded,
    bool Changed = false,
    string? StoredArchive = null,
    string? OperationId = null,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public static UploadPluginArchiveResult Reject(string code, string message) =>
        new(false, ErrorCode: code, ErrorMessage: message);
}
