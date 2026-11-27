using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.Umod;
using System.Net;
using System.Text;

namespace RustServer.PluginCatalog.Api.Tests;

public sealed class UmodVersionProviderTests
{
    [Fact]
    public async Task ReadsReleasePublicationDateInsteadOfRecordUpdateDate()
    {
        Uri? requested = null;
        using var httpClient = new HttpClient(new StubHandler(request =>
        {
            requested = request.RequestUri;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"version":"1.0.8","created_at_atom":"2026-01-31T09:18:14Z","updated_at_atom":"2026-10-22T12:00:00Z"}""",
                    Encoding.UTF8, "application/json")
            };
        }));
        var provider = CreateProvider(httpClient);

        Assert.True(provider.CanHandle(new Uri("https://umod.org/plugins/sleep-protection")));
        var result = await provider.GetLatestAsync(
            "Sleep Protection", "https://umod.org/plugins/sleep-protection", CancellationToken.None);

        Assert.Equal("https://umod.org/plugins/sleep-protection/latest.json", requested?.AbsoluteUri);
        Assert.Equal(new PluginVersionInfo("1.0.8", new DateOnly(2026, 1, 31)), result);
    }

    [Fact]
    public async Task HttpFailurePreservesUpstreamStatusAndMessage()
    {
        using var httpClient = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Content = new StringContent("Rate limit exceeded", Encoding.UTF8, "text/plain")
            }));
        var provider = CreateProvider(httpClient);

        var error = await Assert.ThrowsAsync<VersionProviderOperationException>(() =>
            provider.GetLatestAsync("Backpacks", "https://umod.org/plugins/backpacks", CancellationToken.None));

        Assert.Equal("umod_unavailable", error.Failure.Code);
        Assert.Contains("429", error.Failure.Detail);
        Assert.Contains("Rate limit exceeded", error.Failure.Detail);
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
            provider.GetLatestAsync("Backpacks", "https://umod.org/plugins/backpacks", CancellationToken.None));

        Assert.Equal("umod_unavailable", error.Failure.Code);
        Assert.Contains("GET https://umod.org/plugins/backpacks/latest.json", error.Failure.Detail);
        Assert.Contains("HTTP 200", error.Failure.Detail);
        Assert.Contains("text/html", error.Failure.Detail);
        Assert.Contains("Page title: 'Just a moment...'", error.Failure.Detail);
    }

    private static UmodVersionProvider CreateProvider(HttpClient client) =>
        new(client, Options.Create(new UmodVersionOptions
        {
            BaseUrl = "https://umod.org/",
            SourcePathPrefix = "/plugins/",
            LatestVersionPathTemplate = "plugins/{slug}/latest.json",
            TimeoutSeconds = 15
        }), NullLogger<UmodVersionProvider>.Instance);

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => Task.FromResult(respond(request));
    }
}
