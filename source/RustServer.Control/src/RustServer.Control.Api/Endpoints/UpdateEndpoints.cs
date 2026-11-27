using RustServer.Control.Application.Operations;
using RustServer.Control.Application.Processes;
using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Api.Endpoints;

public static class UpdateEndpoints
{
    public static IEndpointRouteBuilder MapOxideUpdateEndpoints(this IEndpointRouteBuilder app)
    {
        var updates = app.MapGroup("/api/updates");

        updates.MapPost("/oxide", QueueOxideUpdateAsync)
            .WithName("UpdateOxide")
            .WithSummary("Queues an Oxide update operation.")
            .Produces<OperationAcceptedResponse>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status500InternalServerError)
            .ProducesProblem(StatusCodes.Status502BadGateway);

        return app;
    }

    private static async Task<IResult> QueueOxideUpdateAsync(
        IOxideUpdateOperationService updateOperationService,
        CancellationToken cancellationToken)
    {
        try
        {
            var queueResult = await updateOperationService.QueueAsync(cancellationToken);
            if (queueResult.Status == OxideUpdateOperationQueueStatus.ServerRunning)
            {
                return Results.Problem(
                    title: "Rust server is running",
                    detail: "Stop the Rust server before starting an Oxide update.",
                    statusCode: StatusCodes.Status409Conflict);
            }

            if (queueResult.Status == OxideUpdateOperationQueueStatus.OperationInProgress)
            {
                return Results.Problem(
                    title: "Operation already in progress",
                    detail: "A server-mutating update is already pending or running.",
                    statusCode: StatusCodes.Status409Conflict);
            }

            var operation = queueResult.Operation
                ?? throw new InvalidOperationException("An accepted update operation is required.");
            var location = $"/api/operations/{operation.Id}";
            return Results.Accepted(location, OperationAcceptedResponse.From(operation));
        }
        catch (RustServerControlConfigurationException)
        {
            return Results.Problem(
                title: "Rust server control is not configured",
                detail: "Rust server control configuration is incomplete or invalid.",
                statusCode: StatusCodes.Status500InternalServerError);
        }
        catch (RustServerControlException)
        {
            return Results.Problem(
                title: "Unable to determine Rust server status",
                detail: "The Rust server status could not be determined.",
                statusCode: StatusCodes.Status502BadGateway);
        }
        catch (ProcessExecutionException)
        {
            return Results.Problem(
                title: "Unable to start Docker Compose",
                detail: "The Rust server status could not be determined.",
                statusCode: StatusCodes.Status502BadGateway);
        }
    }

}
