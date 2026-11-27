using System.IO.Compression;
using Microsoft.AspNetCore.Mvc;
using RustServer.Plugins.Features.PluginManagement.Commands.UploadPluginArchive;
using RustServer.Plugins.Features.PluginManagement.Models.Git;
using RustServer.Plugins.Features.PluginManagement.Runtime;
using RustServer.Plugins.Infrastructure.EnvironmentState;
using RustServer.Plugins.Features.PluginManagement.Baseline;
using RustServer.Plugins.Infrastructure.Http;

namespace RustServer.Plugins.Features.PluginManagement.Controllers;

/// <summary>Uploads a ZIP as an opaque stored archive, without extraction or Runtime mutation.</summary>
[ApiController]
[Route("api/runtime/plugins")]
public sealed class RuntimePluginArchiveController(
    ManagedFileMapping mapping,
    UploadPluginArchiveHandler handler) : ControllerBase
{
    public const int MaxArchiveBytes = 20 * 1024 * 1024;

    [HttpPost("upload-archive")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxArchiveBytes + 128 * 1024)]
    [ProducesResponseType<UploadPluginArchiveResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status500InternalServerError)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<UploadPluginArchiveResponse>> UploadAsync(
        [FromForm] string? path,
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        var managed = path is null ? null : mapping.FromRuntimePath(path);
        if (managed is null || managed.Repository != RepositoryId.Plugins ||
            !string.Equals(path, managed.RuntimeRelativePath, StringComparison.Ordinal) ||
            !path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            return BadRequest(Error("InvalidPluginPath", "Select an exact installed oxide/plugins/<name>.cs path."));

        var name = managed.RepositoryRelativePath[..^3];
        if (name.Length is < 1 or > 80 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '_' and not '-'))
            return BadRequest(Error("InvalidPluginPath", "Script name is not safe for archive storage."));

        if (file is null || file.Length == 0 || !file.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
            file.FileName.Contains('/') || file.FileName.Contains('\\'))
            return BadRequest(Error("InvalidUploadFile", "Select a nonempty ZIP file."));

        if (file.Length > MaxArchiveBytes)
            return StatusCode(413, Error("UploadTooLarge", "ZIP file exceeds 20 MiB."));

        byte[] archive;
        try
        {
            await using var stream = file.OpenReadStream();
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken);
            if (buffer.Length > MaxArchiveBytes)
                return StatusCode(413, Error("UploadTooLarge", "ZIP file exceeds 20 MiB."));
            archive = buffer.ToArray();

            // Read the central directory only; no extraction or file deployment.
            using var zipBytes = new MemoryStream(archive, writable: false);
            using var zip = new ZipArchive(zipBytes, ZipArchiveMode.Read);
            _ = zip.Entries.Count;
        }
        catch (InvalidDataException)
        {
            return BadRequest(Error("InvalidArchive", "File is not a valid ZIP archive."));
        }

        try
        {
            var result = await handler.HandleAsync(managed, archive, cancellationToken);
            if (result.Succeeded)
                return Ok(new UploadPluginArchiveResponse(
                    managed.RuntimeRelativePath, result.StoredArchive!, file.FileName, archive.Length,
                    result.Changed, result.OperationId!));

            var status = result.ErrorCode switch
            {
                "PluginNotInstalled" => 404,
                "OperationInProgress" or "UploadNotAllowed" or "BaselineNotInitialized" or
                    "PluginFileConflict" => 409,
                "RuntimeUnavailable" => 503,
                _ => 500
            };
            return StatusCode(status, new ApiErrorResponse
            {
                Code = result.ErrorCode!,
                Message = result.ErrorMessage!,
                Details = new Dictionary<string, object?>
                {
                    ["path"] = managed.RuntimeRelativePath, ["operationId"] = result.OperationId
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

public sealed record UploadPluginArchiveResponse(
    string Path, string StoredArchive, string FileName, long Bytes, bool Changed, string OperationId);
