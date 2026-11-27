using Microsoft.AspNetCore.Mvc;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Export;

public static class ExportEndpoints
{
    public static IEndpointRouteBuilder MapCatalogExportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/export", ExportAsync)
            .WithTags("Catalog Content")
            .WithName("ExportCatalog")
            .Produces(StatusCodes.Status200OK, contentType: "application/zip")
            .Produces<ProblemDetails>(StatusCodes.Status500InternalServerError);

        return endpoints;
    }

    private static async Task<IResult> ExportAsync(
        ExportCatalogHandler handler,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var archive = await handler.HandleAsync(cancellationToken);
        httpContext.Response.RegisterForDispose(archive);

        return Results.File(archive.Content, archive.ContentType, "catalog.zip");
    }
}
