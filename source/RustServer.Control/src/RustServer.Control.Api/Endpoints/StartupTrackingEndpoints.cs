using RustServer.Control.Application.Processes;
using RustServer.Control.Application.StartupTracking;
using RustServer.Control.Domain.StartupTracking;
using RustServer.Control.Infrastructure.StartupTracking;
using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Api.Endpoints;

public static class StartupTrackingEndpoints
{
    public static RouteGroupBuilder MapStartupTrackingEndpoints(this RouteGroupBuilder server)
    {
        var startup = server.MapGroup("/startup");

        startup.MapGet("/schema", (IStartupTrackingService trackingService) =>
            Results.Ok(StartupSchemaResponse.From(trackingService.GetSchema())))
            .WithName("GetStartupTrackingSchema")
            .WithSummary("Gets the fixed Rust server startup milestone schema.")
            .Produces<StartupSchemaResponse>(StatusCodes.Status200OK);

        startup.MapGet("", (IStartupTrackingService trackingService, CancellationToken cancellationToken) =>
            ExecuteStartupTrackingOperationAsync(trackingService.GetSnapshotAsync, cancellationToken))
            .WithName("GetStartupTrackingSnapshot")
            .WithSummary("Gets startup progress for the current Rust server run.")
            .Produces<StartupSnapshotResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status500InternalServerError)
            .ProducesProblem(StatusCodes.Status502BadGateway);

        return server;
    }

    private static async Task<IResult> ExecuteStartupTrackingOperationAsync(
        Func<CancellationToken, Task<StartupSnapshot>> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            return Results.Ok(StartupSnapshotResponse.From(await operation(cancellationToken)));
        }
        catch (RustServerControlConfigurationException)
        {
            return Results.Problem(
                title: "Rust server control is not configured",
                detail: "Rust server control configuration is incomplete or invalid.",
                statusCode: StatusCodes.Status500InternalServerError);
        }
        catch (StartupTrackingException)
        {
            return Results.Problem(
                title: "Unable to determine Rust server startup progress",
                detail: "The Rust server startup progress could not be determined.",
                statusCode: StatusCodes.Status502BadGateway);
        }
        catch (ProcessExecutionException)
        {
            return Results.Problem(
                title: "Unable to start Docker",
                detail: "The Rust server startup progress could not be determined.",
                statusCode: StatusCodes.Status502BadGateway);
        }
    }
}
