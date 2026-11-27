using Microsoft.AspNetCore.Mvc;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Transport;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Import;

public static class RestorePreviewEndpoints
{
    public static IEndpointRouteBuilder MapCatalogRestorePreviewEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost("/api/restore/preview", PreviewAsync)
            .WithTags("Catalog Transfer")
            .WithName("PreviewCatalogRestore")
            .WithMetadata(new RequestSizeLimitAttribute(CatalogContentPreviewInputReader.MaximumRequestBytes))
            .Accepts<Stream>("application/json", "application/zip")
            .Produces<CatalogRestorePreview>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)
            .Produces<ProblemDetails>(StatusCodes.Status415UnsupportedMediaType);

        return endpoints;
    }

    private static async Task<IResult> PreviewAsync(
        HttpRequest request,
        RestorePreviewHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request.Body, request.ContentType, cancellationToken);
        return CatalogHttpResults.From(result, Results.Ok);
    }
}
