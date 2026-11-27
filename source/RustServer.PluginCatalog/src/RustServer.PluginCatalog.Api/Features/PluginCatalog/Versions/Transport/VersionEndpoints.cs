using Microsoft.AspNetCore.Mvc;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Transport;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Commands;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Transport;

public sealed record RefreshPluginVersionResponse(
    Guid PluginId,
    Guid SourceId,
    string? PreviousVersion,
    string LatestVersion,
    DateOnly? PublishedDate,
    DateOnly LastCheckedDate,
    string Status);

public static class VersionEndpoints
{
    public static IEndpointRouteBuilder MapVersionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/plugins/{pluginId:guid}/version")
            .WithTags("Plugin versions");

        group.MapPost("/refresh", RefreshAsync)
            .WithName("RefreshPluginVersion")
            .Produces<RefreshPluginVersionResponse>()
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)
            .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);

        return endpoints;
    }

    private static async Task<IResult> RefreshAsync(
        Guid pluginId,
        RefreshPluginVersionHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(
            new RefreshPluginVersionCommand(pluginId),
            cancellationToken);

        return CatalogHttpResults.From(result, refresh => Results.Ok(
            new RefreshPluginVersionResponse(
                refresh.PluginId,
                refresh.SourceId,
                refresh.PreviousVersion,
                refresh.LatestVersion,
                refresh.PublishedDate,
                refresh.LastCheckedDate,
                refresh.WasUpdated ? "updated" : "unchanged")));
    }
}
