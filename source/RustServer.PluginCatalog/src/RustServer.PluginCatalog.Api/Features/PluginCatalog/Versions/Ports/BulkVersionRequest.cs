using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

public sealed record BulkVersionRequest(Guid PluginId, string Name, string SourceUrl);
