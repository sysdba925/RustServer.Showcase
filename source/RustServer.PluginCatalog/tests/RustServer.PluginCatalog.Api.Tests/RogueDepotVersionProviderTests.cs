using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.RogueDepot;
using System.Net;
using System.Text;

namespace RustServer.PluginCatalog.Api.Tests;

public sealed class RogueDepotVersionProviderTests
{
    private const string AutoFarmJson = """
        {
          "plugin": {
            "name": "Auto Farm",
            "slug": "auto-farm",
            "creator": { "username": "Razor", "displayName": "Razor" },
            "currentVersion": "3.3.6",
            "updatedAt": "2026-10-20T14:20:43.206Z",
            "description": "Large description and changelogs are unrelated to the version check.",
            "versions": [
              { "version": "3.3.6", "publishedAt": "2026-10-11T11:24:35.679Z" },
              { "version": "3.3.5", "publishedAt": "2026-09-03T16:47:05.000Z" }
            ]
          }
        }
        """;

    [Fact]
    public async Task ReadsCurrentVersionAndMatchingReleaseDateWithOneAnonymousRequest()
    {
        Uri? requested = null;
        var requestCount = 0;
        using var httpClient = new HttpClient(new StubHandler(request =>
        {
            requestCount++;
            requested = request.RequestUri;
            Assert.Null(request.Headers.Authorization);
            return JsonResponse(AutoFarmJson);
        }));
        var provider = CreateProvider(httpClient);

        Assert.True(provider.CanHandle(new Uri("https://roguedepot.com/listing/Razor/auto-farm")));
        Assert.False(provider.CanHandle(new Uri("https://example.com/listing/Razor/auto-farm")));
        var result = await provider.GetLatestAsync(
            "AutoFarm", "https://roguedepot.com/listing/Razor/auto-farm", CancellationToken.None);

        Assert.Equal(1, requestCount);
        Assert.Equal("https://roguedepot.com/api/v1/listings?name=Auto%20Farm", requested?.AbsoluteUri);
        Assert.Equal(new PluginVersionInfo("3.3.6", new DateOnly(2026, 10, 11)), result);
    }

    [Fact]
    public async Task WrongCreatorOrSlugDoesNotUpdateDifferentPlugin()
    {
        using var httpClient = new HttpClient(new StubHandler(_ =>
            JsonResponse(AutoFarmJson.Replace(
                "\"username\": \"Razor\"", "\"username\": \"someone-else\"",
                StringComparison.Ordinal))));
        var provider = CreateProvider(httpClient);

        var exception = await Assert.ThrowsAsync<VersionProviderOperationException>(() =>
            provider.GetLatestAsync(
                "Auto Farm", "https://roguedepot.com/listing/Razor/auto-farm", CancellationToken.None));

        Assert.Equal("rogue_depot_plugin_not_found", exception.Failure.Code);
    }

    [Fact]
    public async Task MissingListingErrorShowsExactAnonymousGetUrl()
    {
        using var httpClient = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent("{\"error\":\"Plugin not found\"}", Encoding.UTF8, "application/json")
            }));
        var provider = CreateProvider(httpClient);

        var exception = await Assert.ThrowsAsync<VersionProviderOperationException>(() =>
            provider.GetLatestAsync(
                "Make Horses Poop Again",
                "https://roguedepot.com/listing/Razor/make-horses-poop-again",
                CancellationToken.None));

        Assert.Equal("rogue_depot_plugin_not_found", exception.Failure.Code);
        Assert.Contains(
            "GET https://roguedepot.com/api/v1/listings?name=Make%20Horses%20Poop%20Again",
            exception.Failure.Detail);
        Assert.Contains("HTTP 404", exception.Failure.Detail);
    }

    [Fact]
    public async Task HttpRateLimitReturnsUnavailableWithUpstreamDetail()
    {
        using var httpClient = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Content = new StringContent("Slow down", Encoding.UTF8, "text/plain")
            }));
        var provider = CreateProvider(httpClient);

        var exception = await Assert.ThrowsAsync<VersionProviderOperationException>(() =>
            provider.GetLatestAsync(
                "Auto Farm", "https://roguedepot.com/listing/Razor/auto-farm", CancellationToken.None));

        Assert.Equal("rogue_depot_unavailable", exception.Failure.Code);
        Assert.Contains("429", exception.Failure.Detail);
        Assert.Contains("Slow down", exception.Failure.Detail);
    }

    [Fact]
    public async Task Http200HtmlChallengeIsUnavailableWithActualRequestUrlAndPageTitle()
    {
        using var httpClient = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "<html><head><title>Just a moment...</title></head><body>Checking your browser</body></html>",
                    Encoding.UTF8, "text/html")
            }));
        var provider = CreateProvider(httpClient);

        var error = await Assert.ThrowsAsync<VersionProviderOperationException>(() =>
            provider.GetLatestAsync("Auto Farm", "https://roguedepot.com/listing/Razor/auto-farm", CancellationToken.None));

        Assert.Equal("rogue_depot_unavailable", error.Failure.Code);
        Assert.Contains("GET https://roguedepot.com/api/v1/listings?name=Auto%20Farm", error.Failure.Detail);
        Assert.Contains("HTTP 200", error.Failure.Detail);
        Assert.Contains("text/html", error.Failure.Detail);
        Assert.Contains("Page title: 'Just a moment...'", error.Failure.Detail);
    }

    private static RogueDepotVersionProvider CreateProvider(HttpClient httpClient)
    {
        var options = Options.Create(new RogueDepotVersionOptions
        {
            BaseUrl = "https://roguedepot.com/",
            ListingPathPrefix = "/listing/",
            LookupPath = "/api/v1/listings",
            TimeoutSeconds = 15
        });
        var client = new RogueDepotListingClient(
            httpClient, options, NullLogger<RogueDepotListingClient>.Instance);
        return new RogueDepotVersionProvider(client, options);
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
