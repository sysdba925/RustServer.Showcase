using Microsoft.AspNetCore.Mvc;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Transport;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Wipe;

public static class WipeCatalogEndpoints
{
    private const string ConfirmationHeader = "X-Catalog-Wipe-Confirm";
    private const string ConfirmationValue = "delete-all-catalog-data";

    public static IEndpointRouteBuilder MapCatalogWipeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost("/api/wipe", WipeAsync)
            .WithTags("Catalog Content")
            .WithName("WipeCatalog")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);

        return endpoints;
    }

    private static async Task<IResult> WipeAsync(
        HttpRequest request,
        WipeCatalogHandler handler,
        CancellationToken cancellationToken)
    {
        if (request.Headers[ConfirmationHeader].Count != 1
            || !string.Equals(request.Headers[ConfirmationHeader].ToString(),
                ConfirmationValue, StringComparison.Ordinal))
        {
            return CatalogHttpResults.Problem(CatalogFailures.Validation(
                $"The {ConfirmationHeader} header must equal '{ConfirmationValue}'."));
        }

        var result = await handler.HandleAsync(cancellationToken);
        return CatalogHttpResults.From(result, _ => Results.NoContent());
    }
}
