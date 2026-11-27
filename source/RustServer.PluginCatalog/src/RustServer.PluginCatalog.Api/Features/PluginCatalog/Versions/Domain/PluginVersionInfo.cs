namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;

public sealed record PluginVersionInfo(
    string Version,
    DateOnly? PublishedDate);
