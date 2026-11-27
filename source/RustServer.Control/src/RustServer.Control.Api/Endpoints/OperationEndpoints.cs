using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Application.Operations;
using RustServer.Control.Domain.Operations;

namespace RustServer.Control.Api.Endpoints;

public static class OperationEndpoints
{
    public static IEndpointRouteBuilder MapOperationStatusEndpoints(this IEndpointRouteBuilder app)
    {
        var operations = app.MapGroup("/api/operations");

        operations.MapGet("/{id:guid}", GetOperationAsync)
            .WithName("GetOperation")
            .WithSummary("Gets the current state of an asynchronous server-mutation operation.")
            .Produces<OperationResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return app;
    }

    private static async Task<IResult> GetOperationAsync(
        Guid id,
        IOperationStore operationStore,
        ManualUpdateOrchestrator manualUpdate,
        CancellationToken cancellationToken)
    {
        var existing = operationStore.Get(id);

        // Existing operations retain exactly the same shape and lookup behavior.
        if (existing is not null && !existing.Type.IsManualUpdate())
        {
            return Results.Ok(OperationResponse.From(existing));
        }

        try
        {
            var manual = await manualUpdate.FindOperationAsync(id, cancellationToken);
            if (manual is not null)
            {
                return Results.Ok(OperationResponse.From(manual));
            }
        }
        catch (ArgumentException) when (existing is null)
        {
            // An unconfigured optional feature must not change the legacy 404 behavior.
            return Results.NotFound();
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException)
        {
            return Results.Problem(
                title: "Manual Update operation history cannot be read",
                detail: exception.Message,
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return Results.NotFound();
    }
}
