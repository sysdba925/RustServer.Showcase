using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.OnlyPlugins;
using System.Net;
using System.Text;

namespace RustServer.PluginCatalog.Api.Tests;

public sealed class OnlyPluginsVersionProviderTests
{
    private const string GrowTreesId = "700c121c-1830-46d5-8c81-91a272151361";
    private const string GrowTreesUrl = "https://onlyplugins.lol/?page=view&id=" + GrowTreesId;

    // Minimal real-data projection from the provided GrowTrees API response.
    private const string GrowTreesJson = """
        {
          "status": "ok",
          "count": 1,
          "plugins": [
            {
              "id": "700c121c-1830-46d5-8c81-91a272151361",
              "slug": "growtrees",
              "name": "GrowTrees",
              "author": "bmgjet",
              "version": "1.1.6",
              "updated_at": "2026-08-11T07:24:33+00:00",
              "page_url": "https://onlyplugins.lol/?page=view&id=700c121c-1830-46d5-8c81-91a272151361",
              "changelog": "## 1.1.6\n- Update For OnlyPlugins\n"
            }
          ]
        }
        """;

    [Fact]
    public async Task GrowTreesRefreshUsesIdAndReturnsVersionWithoutTreatingUpdatedAtAsReleaseDate()
    {
        Uri? outgoing = null;
        var calls = 0;
        using var httpClient = new HttpClient(new OnlyPluginsResponseHandler(request =>
        {
            calls++;
            outgoing = request.RequestUri;
            Assert.Null(request.Headers.Authorization);
            return JsonResponse(GrowTreesJson);
        }));
        var provider = CreateProvider(httpClient);

        Assert.True(provider.CanHandle(new Uri(GrowTreesUrl)));
        Assert.True(provider.CanHandle(new Uri("https://www.onlyplugins.lol/?id=" + GrowTreesId + "&page=view")));
        Assert.False(provider.CanHandle(new Uri("https://other.example/?page=view&id=" + GrowTreesId)));
        Assert.False(provider.CanHandle(new Uri("https://onlyplugins.lol/?page=view&id=invalid")));
        Assert.False(provider.CanHandle(new Uri("https://onlyplugins.lol/?page=browse&id=" + GrowTreesId)));

        var result = await provider.GetLatestAsync(
            "Some other name", GrowTreesUrl, CancellationToken.None);

        Assert.Equal(1, calls);
        Assert.Equal("https://onlyplugins.lol/?action=api_plugin&id=" + GrowTreesId, outgoing?.AbsoluteUri);
        Assert.Equal(new PluginVersionInfo("1.1.6", null), result);
    }

    [Fact]
    public async Task WrongPluginIdDoesNotApplyAnotherPluginsVersion()
    {
        var wrongPluginId = "700c121c-1830-46d5-8c81-91a272151362";
        var json = GrowTreesJson.Replace(GrowTreesId, wrongPluginId, StringComparison.Ordinal);
        using var httpClient = new HttpClient(new OnlyPluginsResponseHandler(_ => JsonResponse(json)));
        var provider = CreateProvider(httpClient);

        var error = await Assert.ThrowsAsync<VersionProviderOperationException>(() =>
            provider.GetLatestAsync("GrowTrees", GrowTreesUrl, CancellationToken.None));

        Assert.Equal("onlyplugins_plugin_not_found", error.Failure.Code);
    }

    [Fact]
    public async Task NotFoundApiStatusMapsToUnprocessableEntity()
    {
        using var httpClient = new HttpClient(new OnlyPluginsResponseHandler(_ =>
            JsonResponse("""{"status":"not_found","count":0,"plugins":[]}""")));
        var provider = CreateProvider(httpClient);

        var error = await Assert.ThrowsAsync<VersionProviderOperationException>(() =>
            provider.GetLatestAsync("GrowTrees", GrowTreesUrl, CancellationToken.None));

        Assert.Equal("onlyplugins_plugin_not_found", error.Failure.Code);
    }

    [Fact]
    public async Task Html200ChallengeReturnsUpstreamUrlAndPageTitle()
    {
        using var httpClient = new HttpClient(new OnlyPluginsResponseHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "<html><head><title>Just a moment...</title></head><body>Checking browser</body></html>",
                    Encoding.UTF8, "text/html")
            }));
        var provider = CreateProvider(httpClient);

        var error = await Assert.ThrowsAsync<VersionProviderOperationException>(() =>
            provider.GetLatestAsync("GrowTrees", GrowTreesUrl, CancellationToken.None));

        Assert.Equal("onlyplugins_unavailable", error.Failure.Code);
        Assert.Contains("GET https://onlyplugins.lol/?action=api_plugin&id=" + GrowTreesId, error.Failure.Detail);
        Assert.Contains("HTTP 200", error.Failure.Detail);
        Assert.Contains("Page title: 'Just a moment...'", error.Failure.Detail);
    }

    [Fact]
    public void RegisteredProviderIsSelectedByExistingFactory()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ExternalVersions:OnlyPlugins:BaseUrl"] = "https://onlyplugins.lol/",
                ["ExternalVersions:OnlyPlugins:TimeoutSeconds"] = "15"
            }).Build());
        services.AddScoped<IVersionProviderFactory, VersionProviderFactory>();
        services.AddOnlyPluginsVersionProvider();

        using var serviceProvider = services.BuildServiceProvider();
        using var scope = serviceProvider.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<IVersionProviderFactory>();

        Assert.IsType<OnlyPluginsVersionProvider>(factory.Create(new Uri(GrowTreesUrl)));
    }

    private static OnlyPluginsVersionProvider CreateProvider(HttpClient httpClient) =>
        new(
            httpClient,
            Options.Create(new OnlyPluginsVersionOptions
            {
                BaseUrl = "https://onlyplugins.lol/",
                TimeoutSeconds = 15
            }),
            NullLogger<OnlyPluginsVersionProvider>.Instance);

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
}
