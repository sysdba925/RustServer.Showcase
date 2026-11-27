using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.Codefling;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace RustServer.PluginCatalog.Api.Tests;

public sealed class CodeflingVersionProviderTests
{
    [Theory]
    [InlineData("https://codefling.com/plugins/example", true)]
    [InlineData("https://www.codefling.com/plugins/example/", true)]
    [InlineData("https://codefling.com/extensions/custom-item-definitions", true)]
    [InlineData("https://www.codefling.com/extensions/custom-item-definitions/", true)]
    [InlineData("https://codefling.com/extensions", false)]
    [InlineData("https://codefling.com/assets/some-resource", false)]
    [InlineData("https://codefling.com/plugins", false)]
    [InlineData("https://codefling.com/plugins/example/files", false)]
    [InlineData("https://example.com/plugins/example", false)]
    public void CanHandleRecognizesOnlySupportedCodeflingResourceUrls(string url, bool expected)
    {
        using var httpClient = new HttpClient(new FakeHttpMessageHandler(_ => JsonResponse("[]")));
        var provider = CreateProvider(httpClient);

        Assert.Equal(expected, provider.CanHandle(new Uri(url)));
    }

    [Fact]
    public async Task LooksUpExactPluginNameWithEncodedTitleAndReturnsVersionAndUpdatedDate()
    {
        Uri? requestedUri = null;
        using var httpClient = new HttpClient(new FakeHttpMessageHandler(request =>
        {
            requestedUri = request.RequestUri;
            return JsonResponse("""
                [{"title":"Shop UI & More","url":"https://www.codefling.com/plugins/shop-ui","version":" 2.4.0 ","updated":1792540800}]
                """);
        }));
        var provider = CreateProvider(httpClient);

        var result = await provider.GetLatestAsync(
            "Shop UI & More",
            "https://codefling.com/plugins/shop-ui",
            CancellationToken.None);

        Assert.Equal(
            "https://codefling.com/db/?category=2&title=Shop%20UI%20%26%20More",
            requestedUri?.AbsoluteUri);
        Assert.Equal(new PluginVersionInfo("2.4.0", new DateOnly(2026, 10, 21)), result);
    }

    [Fact]
    public async Task LooksUpExtensionWithItsOwnCategoryAndReturnsVersionAndUpdatedDate()
    {
        Uri? requestedUri = null;
        using var httpClient = new HttpClient(new FakeHttpMessageHandler(request =>
        {
            requestedUri = request.RequestUri;
            return JsonResponse("""
                [{"title":"Custom Item Definitions","url":"https://codefling.com/extensions/custom-item-definitions","version":"2.5.4","updated":1785849594}]
                """);
        }));
        var provider = CreateProvider(httpClient);

        var result = await provider.GetLatestAsync(
            "Custom Item Definitions",
            "https://www.codefling.com/extensions/custom-item-definitions",
            CancellationToken.None);

        Assert.Equal(
            "https://codefling.com/db/?category=19&title=Custom%20Item%20Definitions",
            requestedUri?.AbsoluteUri);
        Assert.Equal(new PluginVersionInfo("2.5.4", new DateOnly(2026, 8, 4)), result);
    }

    [Fact]
    public async Task EmptyResponseReturnsCodeflingPluginNotFound()
    {
        using var httpClient = new HttpClient(new FakeHttpMessageHandler(_ => JsonResponse("[]")));
        var provider = CreateProvider(httpClient);

        var exception = await Assert.ThrowsAsync<VersionProviderOperationException>(() =>
            provider.GetLatestAsync(
                "Shop UI",
                "https://codefling.com/plugins/shop-ui",
                CancellationToken.None));

        Assert.Equal("codefling_plugin_not_found", exception.Failure.Code);
        Assert.Equal(CatalogFailureKind.UnprocessableEntity, exception.Failure.Kind);
    }

    [Fact]
    public async Task MatchingTitleWithDifferentUrlReturnsCodeflingPluginNotFound()
    {
        using var httpClient = new HttpClient(new FakeHttpMessageHandler(_ => JsonResponse("""
            [{"title":"Shop UI","url":"https://codefling.com/plugins/another-shop-ui","version":"2.4.0"}]
            """)));
        var provider = CreateProvider(httpClient);

        var exception = await Assert.ThrowsAsync<VersionProviderOperationException>(() =>
            provider.GetLatestAsync(
                "Shop UI",
                "https://www.codefling.com/plugins/shop-ui",
                CancellationToken.None));

        Assert.Equal("codefling_plugin_not_found", exception.Failure.Code);
    }

    [Fact]
    public async Task UpstreamHttpFailureIncludesCodeflingResponseMessage()
    {
        using var httpClient = new HttpClient(new FakeHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Content = new StringContent("Rate limit exceeded", Encoding.UTF8, "text/plain")
            }));
        var provider = CreateProvider(httpClient);

        var error = await Assert.ThrowsAsync<VersionProviderOperationException>(() =>
            provider.GetLatestAsync("Shop UI", "https://codefling.com/plugins/shop-ui", CancellationToken.None));

        Assert.Equal("codefling_unavailable", error.Failure.Code);
        Assert.Contains("429", error.Failure.Detail);
        Assert.Contains("Rate limit exceeded", error.Failure.Detail);
    }

    [Fact]
    public async Task NetworkFailureReturns503FromRefreshEndpoint()
    {
        using var httpClient = new HttpClient(new FakeHttpMessageHandler(_ =>
            throw new HttpRequestException("The test network is unavailable.")));
        await using var factory = new VersionRefreshTests.VersionRefreshApiFactory(
            CreateProvider(httpClient));
        using var client = factory.CreateClient();
        var pluginId = await CreatePluginAsync(client, "Shop UI");
        await CreateCodeflingSourceAsync(client, pluginId);

        using var response = await client.PostAsync($"/api/plugins/{pluginId}/version/refresh", null);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("codefling_unavailable", await GetProblemCodeAsync(response));
        using var details = JsonDocument.Parse(await client.GetStringAsync($"/api/plugins/{pluginId}"));
        Assert.Equal(DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd"), details.RootElement.GetProperty("lastCheckedDate").GetString());
    }

    [Fact]
    public async Task InvalidJsonReturns503FromRefreshEndpoint()
    {
        using var httpClient = new HttpClient(new FakeHttpMessageHandler(_ =>
            JsonResponse("not-json")));
        await using var factory = new VersionRefreshTests.VersionRefreshApiFactory(
            CreateProvider(httpClient));
        using var client = factory.CreateClient();
        var pluginId = await CreatePluginAsync(client, "Shop UI");
        await CreateCodeflingSourceAsync(client, pluginId);

        using var response = await client.PostAsync($"/api/plugins/{pluginId}/version/refresh", null);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("codefling_unavailable", await GetProblemCodeAsync(response));
    }

    [Fact]
    public void RegistersCodeflingProviderForVersionProviderFactory()
    {
        var services = new ServiceCollection();
        services.AddScoped<IVersionProviderFactory, VersionProviderFactory>();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ExternalVersions:Codefling:BaseUrl"] = "https://codefling.com/",
                ["ExternalVersions:Codefling:DatabasePath"] = "/db/",
                ["ExternalVersions:Codefling:Categories:plugins"] = "2",
                ["ExternalVersions:Codefling:Categories:extensions"] = "19",
                ["ExternalVersions:Codefling:TimeoutSeconds"] = "15"
            }).Build());
        services.AddCodeflingVersionProvider();

        using var serviceProvider = services.BuildServiceProvider();
        using var scope = serviceProvider.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<IVersionProviderFactory>();

        Assert.IsType<CodeflingVersionProvider>(
            factory.Create(new Uri("https://codefling.com/plugins/example")));
    }

    [Fact]
    public async Task Http200HtmlChallengeIsUnavailableWithActualRequestUrlAndPageTitle()
    {
        using var httpClient = new HttpClient(new FakeHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "<html><head><title>Just a moment...</title></head><body>Checking your browser</body></html>",
                    Encoding.UTF8, "text/html")
            }));
        var provider = CreateProvider(httpClient);

        var error = await Assert.ThrowsAsync<VersionProviderOperationException>(() =>
            provider.GetLatestAsync("Shop UI", "https://codefling.com/plugins/shop-ui", CancellationToken.None));

        Assert.Equal("codefling_unavailable", error.Failure.Code);
        Assert.Contains("GET https://codefling.com/db/?category=2&title=Shop%20UI", error.Failure.Detail);
        Assert.Contains("HTTP 200", error.Failure.Detail);
        Assert.Contains("text/html", error.Failure.Detail);
        Assert.Contains("Page title: 'Just a moment...'", error.Failure.Detail);
    }

    private static CodeflingVersionProvider CreateProvider(HttpClient httpClient) =>
        new(httpClient, Options.Create(new CodeflingVersionOptions
        {
            BaseUrl = "https://codefling.com/",
            DatabasePath = "/db/",
            Categories = new() { ["plugins"] = "2", ["extensions"] = "19" },
            TimeoutSeconds = 15
        }), NullLogger<CodeflingVersionProvider>.Instance);

    private static async Task<Guid> CreatePluginAsync(HttpClient client, string name)
    {
        using var response = await client.PostAsJsonAsync("/api/plugins", new { name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task CreateCodeflingSourceAsync(HttpClient client, Guid pluginId)
    {
        using var response = await client.PostAsJsonAsync($"/api/plugins/{pluginId}/sources", new
        {
            url = "https://codefling.com/plugins/shop-ui"
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task<string?> GetProblemCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("code").GetString();
    }

    private static HttpResponseMessage JsonResponse(string content) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(content, Encoding.UTF8, "application/json")
        };

    private sealed class FakeHttpMessageHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(responseFactory(request));
    }
}
