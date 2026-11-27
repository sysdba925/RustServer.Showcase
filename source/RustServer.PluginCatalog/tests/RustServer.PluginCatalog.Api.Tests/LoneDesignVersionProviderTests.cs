using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RustServer.PluginCatalog.Api.Features.PluginCatalog;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.LoneDesign;
using System.Net;
using System.Text;

namespace RustServer.PluginCatalog.Api.Tests;

public sealed class LoneDesignVersionProviderTests
{
    private const string SkinnerUrl = "https://lone.design/product/skinner-rust-plugin/";

    [Theory]
    [InlineData(SkinnerUrl, true)]
    [InlineData("https://www.lone.design/product/skinner-rust-plugin", true)]
    [InlineData("https://lone.design/product/ultimate-quests/", true)]
    [InlineData("https://lone.design/product/", false)]
    [InlineData("https://lone.design/product/skinner-rust-plugin/reviews", false)]
    [InlineData("https://example.org/product/skinner-rust-plugin/", false)]
    public void OnlyAcceptsLoneDesignProductUrls(string url, bool expected)
    {
        using var provider = CreateTestServices(_ => JsonResponse("[]"));
        var versionProvider = provider.GetRequiredService<LoneDesignVersionProvider>();

        Assert.Equal(expected, versionProvider.CanHandle(new Uri(url)));
    }

    [Fact]
    public async Task RealFeedSampleMatchesProductsByUrlAndDoesNotUsePageModifiedDate()
    {
        var json = await ReadFixtureAsync();
        var requestCount = 0;
        Uri? requested = null;

        using var services = CreateTestServices(request =>
        {
            requested = request.RequestUri;
            Interlocked.Increment(ref requestCount);
            return JsonResponse(json);
        });
        var provider = services.GetRequiredService<LoneDesignVersionProvider>();

        var skinner = await provider.GetLatestAsync(
            "Different plugin name", "https://www.lone.design/product/skinner-rust-plugin?foo=bar",
            CancellationToken.None);
        var quests = await provider.GetLatestAsync(
            "Ultimate Quests", "https://lone.design/product/ultimate-quests/",
            CancellationToken.None);
        var reward = await provider.GetLatestAsync(
            "Not DailyRewards.cs", "https://lone.design/product/daily-reward/",
            CancellationToken.None);

        Assert.Equal(new PluginVersionInfo("3.1.8", null), skinner);
        Assert.Equal(new PluginVersionInfo("1.0.4", null), quests);
        Assert.Equal(new PluginVersionInfo("1.0.0", null), reward);
        Assert.Equal("https://api.lone.design/plugins.json", requested?.AbsoluteUri);
        Assert.Equal(1, requestCount);
    }

    [Fact]
    public async Task CachedFeedIsSharedAndRefetchedOnceAfter24Hours()
    {
        var json = await ReadFixtureAsync();
        var clock = new LoneDesignTestClock();
        var requestCount = 0;
        using var services = CreateTestServices(_ =>
        {
            Interlocked.Increment(ref requestCount);
            return JsonResponse(json);
        }, clock);
        var provider = services.GetRequiredService<LoneDesignVersionProvider>();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            provider.GetLatestAsync("Skinner", SkinnerUrl, CancellationToken.None)));
        Assert.Equal(1, requestCount);

        clock.Advance(TimeSpan.FromHours(23));
        await provider.GetLatestAsync("Skinner", SkinnerUrl, CancellationToken.None);
        Assert.Equal(1, requestCount);

        clock.Advance(TimeSpan.FromHours(1));
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            provider.GetLatestAsync("Skinner", SkinnerUrl, CancellationToken.None)));
        Assert.Equal(2, requestCount);
    }

    [Fact]
    public async Task FailedRefreshDoesNotPopulateDailyCache()
    {
        var json = await ReadFixtureAsync();
        var callCount = 0;
        using var services = CreateTestServices(_ =>
            Interlocked.Increment(ref callCount) == 1
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : JsonResponse(json));
        var provider = services.GetRequiredService<LoneDesignVersionProvider>();

        var failure = await Assert.ThrowsAsync<VersionProviderOperationException>(() =>
            provider.GetLatestAsync("Skinner", SkinnerUrl, CancellationToken.None));
        var result = await provider.GetLatestAsync("Skinner", SkinnerUrl, CancellationToken.None);

        Assert.Equal("lone_design_unavailable", failure.Failure.Code);
        Assert.Equal(new PluginVersionInfo("3.1.8", null), result);
        Assert.Equal(2, callCount);
    }

    [Fact]
    public async Task MissingProductUrlReturnsNotFoundNotAnArbitraryFilenameMatch()
    {
        var json = await ReadFixtureAsync();
        using var services = CreateTestServices(_ => JsonResponse(json));
        var provider = services.GetRequiredService<LoneDesignVersionProvider>();

        var failure = await Assert.ThrowsAsync<VersionProviderOperationException>(() =>
            provider.GetLatestAsync("Skinner", "https://lone.design/product/not-skinner/", CancellationToken.None));

        Assert.Equal("lone_design_plugin_not_found", failure.Failure.Code);
    }

    [Fact]
    public void RegistersSingletonProviderInExistingFactory()
    {
        using var services = CreateTestServices(_ => JsonResponse("[]"));
        using var scope = services.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<IVersionProviderFactory>();

        Assert.Same(
            services.GetRequiredService<LoneDesignVersionProvider>(),
            factory.Create(new Uri(SkinnerUrl)));
    }

    private static async Task<string> ReadFixtureAsync() =>
        await File.ReadAllTextAsync(Path.Combine(
            AppContext.BaseDirectory, "Fixtures", "LoneDesign", "products.sample.json"));

    private static ServiceProvider CreateTestServices(
        Func<HttpRequestMessage, HttpResponseMessage> responseFactory,
        LoneDesignTestClock? clock = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ExternalVersions:LoneDesign:BaseUrl"] = "https://lone.design/",
                ["ExternalVersions:LoneDesign:ApiBaseUrl"] = "https://api.lone.design/",
                ["ExternalVersions:LoneDesign:PluginsPath"] = "plugins.json",
                ["ExternalVersions:LoneDesign:TimeoutSeconds"] = "15"
            }).Build());
        services.AddSingleton<TimeProvider>(clock ?? new LoneDesignTestClock());
        services.AddScoped<IVersionProviderFactory, VersionProviderFactory>();
        services.AddLoneDesignVersionProvider();
        services.AddHttpClient("LoneDesignVersionFeed")
            .ConfigurePrimaryHttpMessageHandler(() =>
                new LoneDesignResponseHandler(responseFactory));

        return services.BuildServiceProvider();
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
}
