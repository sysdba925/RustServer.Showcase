using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.RustHq;
using System.Net;
using System.Text;

namespace RustServer.PluginCatalog.Api.Tests;

public sealed class RustHqVersionProviderTests
{
    private const string AlphaLootJson = """
        {
          "product_id": "267450880884736000",
          "name": "AlphaLoot",
          "slug": "alphaloot",
          "url": "https://rusthq.com/product/alphaloot",
          "manifest_url": "https://data.rusthq.com/v1/product/alphaloot.json",
          "category": "Plugins",
          "version": "3.1.50",
          "updated_at": "2026-07-02T03:26:21.000Z",
          "description": "This unrelated field is ignored."
        }
        """;

    [Fact]
    public async Task GetsVersionAndUtcUpdateDateFromSpecificProduct()
    {
        Uri? requested = null;
        using var httpClient = new HttpClient(new RustHqResponseHandler(request =>
        {
            requested = request.RequestUri;
            return JsonResponse(AlphaLootJson);
        }));
        var provider = CreateProvider(httpClient);

        Assert.True(provider.CanHandle(new Uri("https://rusthq.com/product/alphaloot")));
        Assert.False(provider.CanHandle(new Uri("https://example.com/product/alphaloot")));
        var result = await provider.GetLatestAsync(
            "AlphaLoot 2.0", "https://rusthq.com/product/alphaloot", CancellationToken.None);

        Assert.Equal("https://data.rusthq.com/v1/product/alphaloot.json", requested?.AbsoluteUri);
        Assert.Equal(new PluginVersionInfo("3.1.50", new DateOnly(2026, 7, 2)), result);
    }

    [Fact]
    public async Task ReadsApplicationProductVersionWithoutPluginCategoryRestriction()
    {
        Uri? requested = null;
        const string responseJson = """
            {
              "product_id": "application-fixture",
              "name": "AlphaLoot Profile Editor",
              "slug": "alphaloot-profile-editor",
              "url": "https://rusthq.com/product/alphaloot-profile-editor",
              "category": "Applications",
              "version": "2.0.28",
              "updated_at": "2026-02-10T00:00:00.000Z"
            }
            """;

        using var httpClient = new HttpClient(new RustHqResponseHandler(request =>
        {
            requested = request.RequestUri;
            return JsonResponse(responseJson);
        }));
        var provider = CreateProvider(httpClient);

        var result = await provider.GetLatestAsync(
            "AlphaLoot Profile Editor",
            "https://rusthq.com/product/alphaloot-profile-editor",
            CancellationToken.None);

        Assert.Equal("https://data.rusthq.com/v1/product/alphaloot-profile-editor.json",
            requested?.AbsoluteUri);
        Assert.Equal(new PluginVersionInfo("2.0.28", new DateOnly(2026, 2, 10)), result);
    }

    [Fact]
    public async Task SubsequentChecksFetchOnlyTheirRequestedProductWithoutCache()
    {
        var requested = new List<string>();
        using var httpClient = new HttpClient(new RustHqResponseHandler(request =>
        {
            requested.Add(request.RequestUri!.AbsoluteUri);
            Assert.Empty(request.Headers.IfNoneMatch);
            return JsonResponse(AlphaLootJson);
        }));
        var provider = CreateProvider(httpClient);

        await provider.GetLatestAsync(
            "AlphaLoot", "https://rusthq.com/product/alphaloot", CancellationToken.None);
        await provider.GetLatestAsync(
            "AlphaLoot", "https://rusthq.com/product/alphaloot", CancellationToken.None);

        Assert.Equal(2, requested.Count);
        Assert.All(requested, url => Assert.Equal(
            "https://data.rusthq.com/v1/product/alphaloot.json", url));
    }

    [Fact]
    public async Task MissingProductReturnsNotFound()
    {
        using var httpClient = new HttpClient(new RustHqResponseHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent("Product not found", Encoding.UTF8, "text/plain")
            }));
        var provider = CreateProvider(httpClient);

        var error = await Assert.ThrowsAsync<VersionProviderOperationException>(() =>
            provider.GetLatestAsync("Missing", "https://rusthq.com/product/missing", CancellationToken.None));

        Assert.Equal("rusthq_plugin_not_found", error.Failure.Code);
    }

    [Fact]
    public async Task InvalidProductIdentityReturnsUnavailable()
    {
        using var httpClient = new HttpClient(new RustHqResponseHandler(_ =>
            JsonResponse(AlphaLootJson.Replace(
                "\"slug\": \"alphaloot\"", "\"slug\": \"other\"", StringComparison.Ordinal))));
        var provider = CreateProvider(httpClient);

        var error = await Assert.ThrowsAsync<VersionProviderOperationException>(() =>
            provider.GetLatestAsync("AlphaLoot", "https://rusthq.com/product/alphaloot", CancellationToken.None));

        Assert.Equal("rusthq_unavailable", error.Failure.Code);
    }

    [Fact]
    public async Task Http200HtmlChallengeIsUnavailableWithActualRequestUrlAndPageTitle()
    {
        using var httpClient = new HttpClient(new RustHqResponseHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "<html><head><title>Just a moment...</title></head><body>Checking your browser</body></html>",
                    Encoding.UTF8, "text/html")
            }));
        var provider = CreateProvider(httpClient);

        var error = await Assert.ThrowsAsync<VersionProviderOperationException>(() =>
            provider.GetLatestAsync("AlphaLoot", "https://rusthq.com/product/alphaloot", CancellationToken.None));

        Assert.Equal("rusthq_unavailable", error.Failure.Code);
        Assert.Contains("GET https://data.rusthq.com/v1/product/alphaloot.json", error.Failure.Detail);
        Assert.Contains("HTTP 200", error.Failure.Detail);
        Assert.Contains("text/html", error.Failure.Detail);
        Assert.Contains("Page title: 'Just a moment...'", error.Failure.Detail);
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private static RustHqVersionProvider CreateProvider(HttpClient httpClient)
    {
        var options = Options.Create(new RustHqVersionOptions
        {
            BaseUrl = "https://rusthq.com/",
            ProductPathPrefix = "/product/",
            ManifestBaseUrl = "https://data.rusthq.com/",
            ProductManifestPathTemplate = "/v1/product/{slug}.json",
            TimeoutSeconds = 15
        });
        var client = new RustHqProductClient(
            httpClient, options, NullLogger<RustHqProductClient>.Instance);
        return new RustHqVersionProvider(client, options);
    }
}
