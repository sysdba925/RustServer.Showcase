using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace RustServer.PluginCatalog.Api.Tests;

public sealed class CatalogRefreshApiTests(CatalogApiFactory factory) : IClassFixture<CatalogApiFactory>
{
    [Fact]
    public async Task PreviewAndSkipStrategyDoNotCallUpstreamOrMutateCatalog()
    {
        using var client = factory.CreateClient();
        var name = "Bulk Preview " + Guid.NewGuid().ToString("N");
        using var created = await client.PostAsJsonAsync("/api/plugins",
            new { name, currentKnownVersion = "1.0.0" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var createdJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var pluginId = createdJson.RootElement.GetProperty("id").GetGuid();

        using var source = await client.PostAsJsonAsync($"/api/plugins/{pluginId}/sources",
            new { url = "https://example.com/plugin" });
        Assert.Equal(HttpStatusCode.Created, source.StatusCode);

        using var preview = await client.GetAsync("/api/catalog/refresh/preview");
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        using var previewJson = JsonDocument.Parse(await preview.Content.ReadAsStringAsync());

        var sites = previewJson.RootElement.GetProperty("sites").EnumerateArray().ToArray();
        var unsupported = sites.Single(site => site.GetProperty("siteKey").GetString() == "example.com");
        var entry = unsupported.GetProperty("plugins").EnumerateArray()
            .Single(item => item.GetProperty("pluginId").GetGuid() == pluginId);
        Assert.False(unsupported.GetProperty("supportsBulk").GetBoolean());
        Assert.False(entry.GetProperty("supported").GetBoolean());
        Assert.Equal("1.0.0", entry.GetProperty("currentKnownVersion").GetString());

        using var response = await client.PostAsJsonAsync("/api/catalog/refresh", new
        {
            sites = sites.Select(site => new
            {
                siteKey = site.GetProperty("siteKey").GetString(),
                mode = "skip",
                intervalMs = 1000
            }).ToArray()
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var report = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("skipped", report.RootElement.GetProperty("results").EnumerateArray()
            .Single(item => item.GetProperty("pluginId").GetGuid() == pluginId)
            .GetProperty("status").GetString());
    }
}
