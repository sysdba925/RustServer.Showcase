namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.LoneDesign;

internal sealed record LoneDesignPluginVersionEntry(
    string? Name,
    string? Filename,
    string? Version,
    string? Url);
