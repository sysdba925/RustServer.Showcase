using Microsoft.AspNetCore.Mvc;
using RustServer.Plugins.Features.PluginManagement.Commands.SetPluginState;
using RustServer.Plugins.Features.PluginManagement.Models.Git;
using RustServer.Plugins.Features.PluginManagement.Runtime;
using RustServer.Plugins.Infrastructure.Http;

namespace RustServer.Plugins.Features.PluginManagement.Controllers;

[ApiController]
[Route("api/runtime/plugins")]
public sealed class RuntimePluginsController(
    IPluginRuntimeFiles plugins,
    ManagedFileMapping mapping,
    SetPluginStateHandler handler,
    ILogger<RuntimePluginsController> logger) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<GetRuntimePluginsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<GetRuntimePluginsResponse>> GetAsync(CancellationToken cancellationToken)
    {
        try
        {
            var files = await plugins.ListPluginsAsync(cancellationToken);
            var response = new List<RuntimePluginResponse>(files.Count);
            foreach (var item in files)
            {
                var version = await plugins.GetInstalledVersionAsync(item, cancellationToken);
                response.Add(new RuntimePluginResponse(
                    Path.GetFileNameWithoutExtension(item.File.RepositoryRelativePath),
                    item.File.RuntimeRelativePath,
                    StateName(item.State),
                    version));
            }

            return Ok(new GetRuntimePluginsResponse(response));
        }
        catch (Exception exception) when (exception is RuntimeFilesException or IOException or UnauthorizedAccessException)
        {
            logger.LogError(exception, "Runtime plugins could not be listed");
            return StatusCode(StatusCodes.Status503ServiceUnavailable, Error(
                "RuntimeUnavailable", "Runtime plugin files are unavailable or unsafe."));
        }
    }

    [HttpPut("state")]
    [ProducesResponseType<SetRuntimePluginStateResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status500InternalServerError)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status502BadGateway)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<SetRuntimePluginStateResponse>> SetStateAsync(
        [FromBody] SetRuntimePluginStateRequest? request,
        CancellationToken cancellationToken)
    {
        var path = request?.Path;
        var file = path is null ? null : mapping.FromRuntimePath(path);
        if (file is null || file.Repository != RepositoryId.Plugins ||
            !string.Equals(file.RuntimeRelativePath, path, StringComparison.Ordinal) ||
            !path!.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(Error("InvalidPluginPath", "A logical oxide/plugins/<name>.cs path is required."));
        }

        var result = await handler.HandleAsync(file, request.Enabled, cancellationToken);
        if (result.Succeeded)
        {
            return Ok(new SetRuntimePluginStateResponse(
                file.RuntimeRelativePath, StateName(result.State), result.Rcon, result.OperationId));
        }

        var status = result.ErrorCode switch
        {
            "InvalidPluginName" => StatusCodes.Status400BadRequest,
            "PluginNotInstalled" => StatusCodes.Status404NotFound,
            "OperationInProgress" or "PluginFileConflict" => StatusCodes.Status409Conflict,
            "ServerStatusUnavailable" or "RuntimeUnavailable" => StatusCodes.Status503ServiceUnavailable,
            "RconUnloadFailed" or "RconLoadFailed" => StatusCodes.Status502BadGateway,
            _ => StatusCodes.Status500InternalServerError
        };
        return StatusCode(status, new ApiErrorResponse
        {
            Code = result.ErrorCode!,
            Message = result.ErrorMessage!,
            Details = new Dictionary<string, object?>
            {
                ["path"] = file.RuntimeRelativePath,
                ["state"] = StateName(result.State),
                ["rcon"] = result.Rcon,
                ["operationId"] = result.OperationId,
                ["compensationSucceeded"] = result.CompensationSucceeded
            }
        });
    }

    private static ApiErrorResponse Error(string code, string message) =>
        new() { Code = code, Message = message };

    private static string StateName(PluginFileState state) =>
        state.ToString().ToLowerInvariant();
}

public sealed record GetRuntimePluginsResponse(IReadOnlyList<RuntimePluginResponse> Plugins);

public sealed record RuntimePluginResponse(string Name, string Path, string State, string? InstalledVersion);

public sealed record SetRuntimePluginStateRequest(string? Path, bool Enabled);

public sealed record SetRuntimePluginStateResponse(string Path, string State, string Rcon, string? OperationId);
