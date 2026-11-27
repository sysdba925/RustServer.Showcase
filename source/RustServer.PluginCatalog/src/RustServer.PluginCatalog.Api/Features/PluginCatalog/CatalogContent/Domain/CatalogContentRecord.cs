using System.Text.Json;
using System.Text.Json.Serialization;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

public sealed class CatalogContentRecord
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement> Fields { get; set; } = [];
}
