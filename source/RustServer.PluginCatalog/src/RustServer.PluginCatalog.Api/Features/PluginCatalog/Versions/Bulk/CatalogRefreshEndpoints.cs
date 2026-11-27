using Microsoft.AspNetCore.Mvc;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Transport;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Bulk;

public static class CatalogRefreshEndpoints
{
    public static IEndpointRouteBuilder MapCatalogRefreshEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/catalog/refresh").WithTags("Catalog versions");

        group.MapGet("/preview", async (RefreshCatalogPlanHandler handler, CancellationToken ct) =>
                Results.Ok(await handler.HandleAsync(ct)))
            .WithName("PreviewCatalogRefresh")
            .Produces<CatalogRefreshPlan>();

        group.MapPost("", async (
                [FromBody] CatalogRefreshRequest request,
                RefreshCatalogHandler handler,
                CancellationToken ct) =>
                CatalogHttpResults.From(await handler.HandleAsync(request, ct), report => Results.Ok(report)))
            .WithName("RefreshCatalog")
            .Produces<CatalogRefreshReport>()
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest);

        return endpoints;
    }
}
