using System.Text;
using Microsoft.AspNetCore.Mvc;
using RustServer.Plugins.Features.PluginManagement.Commands.UploadPluginScript;
using RustServer.Plugins.Features.PluginManagement.Models.Git;
using RustServer.Plugins.Features.PluginManagement.Runtime;
using RustServer.Plugins.Infrastructure.EnvironmentState;
using RustServer.Plugins.Features.PluginManagement.Baseline;
using RustServer.Plugins.Infrastructure.Http;

namespace RustServer.Plugins.Features.PluginManagement.Controllers;

[ApiController]
[Route("api/runtime/plugins")]
public sealed class RuntimePluginUploadController(
    ManagedFileMapping mapping,
    UploadPluginScriptHandler handler) : ControllerBase
{
    private const int MaxScriptBytes = 20 * 1024 * 1024;

    [HttpPost("upload-script")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxScriptBytes + 128 * 1024)]
    [ProducesResponseType<UploadPluginScriptResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status500InternalServerError)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<UploadPluginScriptResponse>> UploadAsync(
        [FromForm] string? path,
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        var managed = path is null ? null : mapping.FromRuntimePath(path);
        if (managed is null || managed.Repository != RepositoryId.Plugins ||
            !string.Equals(path, managed.RuntimeRelativePath, StringComparison.Ordinal) ||
            !path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(Error("InvalidPluginPath", "Select an exact logical oxide/plugins/<name>.cs path."));
        }

        if (file is null || file.Length == 0 || !file.FileName.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(Error("InvalidUploadFile", "A nonempty .cs script is required. ZIP is not yet supported."));
        }

        if (file.Length > MaxScriptBytes)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge, Error("UploadTooLarge", "C# script exceeds 20 MiB."));
        }

        if (!string.Equals(file.FileName, managed.RepositoryRelativePath, StringComparison.Ordinal))
        {
            return BadRequest(Error("FileNameMismatch", "The .cs filename must exactly match the installed script."));
        }

        byte[] bytes;
        try
        {
            await using var stream = file.OpenReadStream();
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory, cancellationToken);
            if (memory.Length > MaxScriptBytes)
                return StatusCode(StatusCodes.Status413PayloadTooLarge, Error("UploadTooLarge", "C# script exceeds 20 MiB."));
            bytes = memory.ToArray();
            var decoder = new UTF8Encoding(false, true);
            var text = decoder.GetString(bytes);
            if (string.IsNullOrWhiteSpace(text) || text.Contains('\0'))
            {
                return BadRequest(Error("InvalidScriptEncoding", "Script must contain nonempty UTF-8 C# text."));
            }
        }
        catch (DecoderFallbackException)
        {
            return BadRequest(Error("InvalidScriptEncoding", "Script must contain valid UTF-8 text."));
        }

        try
        {
            var result = await handler.HandleAsync(managed, bytes, cancellationToken);
            if (result.Succeeded)
            {
                return Ok(new UploadPluginScriptResponse(
                    managed.RuntimeRelativePath, result.State, result.Changed, result.OperationId!));
            }

            var status = result.ErrorCode switch
            {
                "InvalidUploadFile" or "FileNameMismatch" => StatusCodes.Status400BadRequest,
                "PluginNotInstalled" => StatusCodes.Status404NotFound,
                "OperationInProgress" or "UploadNotAllowed" or "BaselineNotInitialized" or
                    "PluginFileConflict" or "PluginNotManaged" or "RuntimeAlreadyModified" =>
                    StatusCodes.Status409Conflict,
                "RuntimeUnavailable" or "BaselineGitObjectUnavailable" => StatusCodes.Status503ServiceUnavailable,
                _ => StatusCodes.Status500InternalServerError
            };

            return StatusCode(status, new ApiErrorResponse
            {
                Code = result.ErrorCode!,
                Message = result.ErrorMessage!,
                Details = new Dictionary<string, object?>
                {
                    ["path"] = managed.RuntimeRelativePath,
                    ["state"] = result.State,
                    ["operationId"] = result.OperationId
                }
            });
        }
        catch (EnvironmentStateException)
        {
            return StatusCode(500, Error("EnvironmentStateCorrupted", "The persisted Environment is corrupted."));
        }
        catch (BaselineStateException)
        {
            return StatusCode(500, Error("BaselineStateCorrupted", "The persisted Baseline is corrupted."));
        }
    }

    private static ApiErrorResponse Error(string code, string message) => new() { Code = code, Message = message };
}

public sealed record UploadPluginScriptResponse(string Path, string State, bool Changed, string OperationId);
