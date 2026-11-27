using System.Text.Json;
using System.Text.Json.Serialization;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

public sealed class CatalogContentDocument
{
    [JsonPropertyName("plugins")]
    public List<CatalogContentRecord> Plugins { get; set; } = [];

    [JsonPropertyName("plugin_sources")]
    public List<CatalogContentRecord> PluginSources { get; set; } = [];

    [JsonPropertyName("plugin_media")]
    public List<CatalogContentRecord> PluginMedia { get; set; } = [];

    [JsonPropertyName("sites")]
    public List<CatalogContentRecord> Sites { get; set; } = [];

    [JsonPropertyName("tags")]
    public List<CatalogContentRecord> Tags { get; set; } = [];

    [JsonPropertyName("folders")]
    public List<CatalogContentRecord> Folders { get; set; } = [];

    [JsonPropertyName("plugin_tags")]
    public List<CatalogContentRecord> PluginTags { get; set; } = [];

    [JsonPropertyName("plugin_folders")]
    public List<CatalogContentRecord> PluginFolders { get; set; } = [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement> AdditionalFields { get; set; } = [];
}
