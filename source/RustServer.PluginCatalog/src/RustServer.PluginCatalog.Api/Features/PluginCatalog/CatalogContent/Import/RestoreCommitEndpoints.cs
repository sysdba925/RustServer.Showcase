using Microsoft.AspNetCore.Mvc;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Transport;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;

public static class RestoreCommitEndpoints
{
    public static IEndpointRouteBuilder MapCatalogRestoreCommitEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/restore/commit", CommitAsync)
            .WithTags("Catalog Content")
            .WithName("CommitCatalogRestore")
            .WithMetadata(new RequestSizeLimitAttribute(CatalogContentPreviewInputReader.MaximumRequestBytes))
            .Accepts<Stream>("application/json", "application/zip")
            .Produces<CatalogImportOutcome>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)
            .Produces<ProblemDetails>(StatusCodes.Status415UnsupportedMediaType)
            .Produces<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)
            .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);

        return endpoints;
    }

    private static async Task<IResult> CommitAsync(
        HttpRequest request,
        RestoreCommitHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request.Body, request.ContentType, cancellationToken);
        if (!result.IsSuccess)
        {
            return CatalogHttpResults.Problem(result.Failure!);
        }

        return Results.Ok(result.Value);
    }
}
