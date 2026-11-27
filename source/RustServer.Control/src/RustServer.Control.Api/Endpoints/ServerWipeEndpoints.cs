using RustServer.Control.Application.Operations;
using RustServer.Control.Application.Processes;
using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Api.Endpoints;

public static class ServerWipeEndpoints
{
    public static RouteGroupBuilder MapServerWipeEndpoints(this RouteGroupBuilder server)
    {
        server.MapPost("/wipe", QueueWipeAsync)
            .WithName("WipeServer")
            .WithSummary("Queues an explicit wipe operation. Rust must remain stopped while it runs.")
            .Produces<OperationAcceptedResponse>(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status500InternalServerError)
            .ProducesProblem(StatusCodes.Status502BadGateway);

        return server;
    }

    private static async Task<IResult> QueueWipeAsync(
        WipePlanRequest request,
        IWipeOperationService wipeOperationService,
        CancellationToken cancellationToken)
    {
        var plan = request.ToDomain();
        try
        {
            var queueResult = await wipeOperationService.QueueAsync(plan, cancellationToken);
            if (queueResult.Status == WipeOperationQueueStatus.ServerRunning)
            {
                return Results.Problem(
                    title: "Rust server is running",
                    detail: "Stop the Rust server before starting a wipe.",
                    statusCode: StatusCodes.Status409Conflict);
            }

            if (queueResult.Status == WipeOperationQueueStatus.OperationInProgress)
            {
                return Results.Problem(
                    title: "Operation already in progress",
                    detail: "A server-mutating operation is already pending or running.",
                    statusCode: StatusCodes.Status409Conflict);
            }

            if (queueResult.Status == WipeOperationQueueStatus.InvalidPlan)
            {
                return Results.ValidationProblem(
                    new Dictionary<string, string[]>
                    {
                        ["plan"] = [queueResult.ValidationError ?? "The wipe plan is invalid."]
                    });
            }

            var operation = queueResult.Operation
                ?? throw new InvalidOperationException("An accepted wipe operation is required.");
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
