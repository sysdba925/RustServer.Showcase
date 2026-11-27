using RustServer.Control.Application.NetworkAccess;
using RustServer.Control.Application.Operations;
using RustServer.Control.Application.Processes;
using RustServer.Control.Application.Servers;
using RustServer.Control.Domain.Servers;
using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Api.Endpoints;

public static class ServerLifecycleEndpoints
{
    public static RouteGroupBuilder MapServerStatusEndpoint(this RouteGroupBuilder server)
    {
        server.MapGet("/status", (IServerControl control, CancellationToken cancellationToken) =>
            ExecuteControlOperationAsync(control.GetStatusAsync, cancellationToken))
            .WithName("GetServerStatus")
            .WithSummary("Gets Docker lifecycle and Rust server readiness state.")
            .Produces<ServerStatus>(StatusCodes.Status200OK);

        return server;
    }

    public static RouteGroupBuilder MapServerLifecycleEndpoints(this RouteGroupBuilder server)
    {
        server.MapPost("/start", (
            IServerControl control,
            IOperationStore operationStore,
            CancellationToken cancellationToken) =>
            ExecuteLifecycleMutationAsync(control.StartAsync, operationStore, cancellationToken))
            .WithName("StartServer")
            .WithSummary("Starts the Rust server.")
            .Produces<ServerStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status502BadGateway);

        server.MapPost("/stop", (
            IServerControl control,
            IOperationStore operationStore,
            CancellationToken cancellationToken) =>
            ExecuteLifecycleMutationAsync(control.StopAsync, operationStore, cancellationToken))
            .WithName("StopServer")
            .WithSummary("Stops the Rust server.")
            .Produces<ServerStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status409Conflict);

        server.MapPost("/restart", (
            IServerControl control,
            IOperationStore operationStore,
            CancellationToken cancellationToken) =>
            ExecuteLifecycleMutationAsync(control.RestartAsync, operationStore, cancellationToken))
            .WithName("RestartServer")
            .WithSummary("Restarts the Rust server.")
            .Produces<ServerStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status502BadGateway);

        return server;
    }

    private static async Task<IResult> ExecuteControlOperationAsync(
        Func<CancellationToken, Task<ServerStatus>> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            return Results.Ok(await operation(cancellationToken));
        }
        catch (RustServerControlConfigurationException exception)
        {
            return Results.Problem(
                title: "Rust server control is not configured",
                detail: exception.Message,
                statusCode: StatusCodes.Status500InternalServerError);
        }
        catch (RustServerMutationInProgressException)
        {
            return Results.Problem(
                title: "Server mutation in progress",
                detail: "A server-mutating update is pending or running.",
                statusCode: StatusCodes.Status409Conflict);
        }
        catch (RustServerControlException exception)
        {
            return Results.Problem(
                title: "Rust server control operation failed",
                detail: exception.Message,
                statusCode: StatusCodes.Status502BadGateway);
        }
        catch (NetworkAccessRuleApplicationException)
        {
            return Results.Problem(
                title: "Network access rules were not applied",
                detail: "The Rust container started, but the privileged NetworkAccess helper did not apply its rules.",
                statusCode: StatusCodes.Status502BadGateway);
        }
        catch (ProcessExecutionException exception)
        {
            return Results.Problem(
                title: "Unable to start Docker Compose",
                detail: exception.Message,
                statusCode: StatusCodes.Status502BadGateway);
        }
    }

    private static Task<IResult> ExecuteLifecycleMutationAsync(
        Func<CancellationToken, Task<ServerStatus>> operation,
        IOperationStore operationStore,
        CancellationToken cancellationToken)
    {
        if (operationStore.HasActiveServerMutation())
        {
            return Task.FromResult<IResult>(Results.Problem(
                title: "Server mutation in progress",
                detail: "A server-mutating update is pending or running.",
                statusCode: StatusCodes.Status409Conflict));
        }

        return ExecuteControlOperationAsync(operation, cancellationToken);
    }
}
