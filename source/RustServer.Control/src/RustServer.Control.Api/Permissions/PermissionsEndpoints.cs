using System.Text.Json.Serialization;
using RustServer.Control.Application.Permissions;
using RustServer.Control.Application.Processes;
using RustServer.Control.Application.Servers;
using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Api.Permissions;

public static class PermissionsEndpoints
{
    public static RouteGroupBuilder MapPermissionsEndpoints(this RouteGroupBuilder server)
    {
        server.MapGet("/permissions", async (
                GetPermissionsQueryHandler handler, CancellationToken cancellationToken) =>
                await ExecuteAsync(() => handler.HandleAsync(cancellationToken)))
            .WithName("GetServerPermissions")
            .WithSummary("Previews a fresh read-only diff between Auth privileged users and Rust users.cfg.")
            .Produces<PermissionsPreview>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status500InternalServerError)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        server.MapPost("/permissions/apply", async (
                ApplyPermissionsRequest request,
                ApplyPermissionsCommandHandler handler,
                CancellationToken cancellationToken) =>
                await ExecuteAsync(() => handler.HandleAsync(request.PreviewVersion, cancellationToken)))
            .WithName("ApplyServerPermissions")
            .WithSummary("Under the server mutation lock, rechecks the preview token and applies Rust privileges.")
            .Produces<ApplyPermissionsResult>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status500InternalServerError)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return server;
    }

    private static async Task<IResult> ExecuteAsync<T>(Func<Task<T>> operation)
    {
        try
        {
            return Results.Ok(await operation());
        }
        catch (PermissionsException exception) when (exception.StatusCode == 400)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["previewVersion"] = [exception.Message]
            });
        }
        catch (PermissionsException exception)
        {
            return Results.Problem(
                title: "Server permissions operation was not completed",
                detail: exception.Message,
                statusCode: exception.StatusCode,
                extensions: new Dictionary<string, object?> { ["code"] = exception.Code });
        }
        catch (RustServerControlConfigurationException)
        {
            return Failure("rustNotConfigured", 503, "Rust server control is not configured.");
        }
        catch (RustServerControlException)
        {
            return Failure("rustStatusUnavailable", 502, "Rust server status could not be determined.");
        }
        catch (ProcessExecutionException)
        {
            return Failure("rustStatusUnavailable", 502, "Rust server status could not be determined.");
        }
        catch (RconClientConfigurationException)
        {
            return Failure("permissionsRconFailed", 502, "Rust RCON is not configured.");
        }
        catch (RconClientException)
        {
            return Failure("permissionsRconFailed", 502, "Rust RCON is unavailable.");
        }
    }

    private static IResult Failure(string code, int status, string detail) =>
        Results.Problem(
            title: "Server permissions operation was not completed",
            detail: detail, statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}

/// <summary>
/// Optimistic precondition returned by GET /api/server/permissions.
/// </summary>
public sealed record ApplyPermissionsRequest([property: JsonRequired] string PreviewVersion);
