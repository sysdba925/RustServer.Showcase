using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;
using RustServer.PluginCatalog.Api.Infrastructure.Persistence.PostgreSql;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace RustServer.PluginCatalog.Api.Tests;

public sealed class VersionRefreshTests
{
    [Fact]
    public async Task RefreshUpdatesStoredVersionAndPublicationDate()
    {
        await using var factory = new VersionRefreshApiFactory(
            new FakeVersionProvider(
                "github.com",
                new PluginVersionInfo("1.3.0", new DateOnly(2026, 10, 21))));
        using var client = factory.CreateClient();
        var pluginId = await CreatePluginAsync(client, "1.2.0", new DateOnly(2026, 10, 1));
        await CreateSourceAsync(client, pluginId);

        using var refresh = await client.PostAsync($"/api/plugins/{pluginId}/version/refresh", null);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        using var response = JsonDocument.Parse(await refresh.Content.ReadAsStringAsync());
        Assert.Equal("updated", response.RootElement.GetProperty("status").GetString());
        Assert.Equal("1.2.0", response.RootElement.GetProperty("previousVersion").GetString());
        Assert.Equal("1.3.0", response.RootElement.GetProperty("latestVersion").GetString());
        Assert.Equal("2026-10-21", response.RootElement.GetProperty("publishedDate").GetString());

        using var details = JsonDocument.Parse(await client.GetStringAsync($"/api/plugins/{pluginId}"));
        Assert.Equal("1.3.0", details.RootElement.GetProperty("currentKnownVersion").GetString());
        Assert.Equal("2026-10-21", details.RootElement.GetProperty("lastPublishedDate").GetString());
        Assert.Equal(DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd"), details.RootElement.GetProperty("lastCheckedDate").GetString());
        Assert.Equal(details.RootElement.GetProperty("lastCheckedDate").GetString(), response.RootElement.GetProperty("lastCheckedDate").GetString());
    }

    [Fact]
    public async Task RefreshWithSameMetadataReturnsUnchanged()
    {
        var publishedDate = new DateOnly(2026, 10, 21);
        await using var factory = new VersionRefreshApiFactory(
            new FakeVersionProvider(
                "github.com",
                new PluginVersionInfo("1.3.0", publishedDate)));
        using var client = factory.CreateClient();
        var pluginId = await CreatePluginAsync(client, "1.3.0", publishedDate);
        await CreateSourceAsync(client, pluginId);

        using var before = JsonDocument.Parse(await client.GetStringAsync($"/api/plugins/{pluginId}"));
        var updatedAt = before.RootElement.GetProperty("updatedAt").GetString();

        using var refresh = await client.PostAsync($"/api/plugins/{pluginId}/version/refresh", null);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        using var response = JsonDocument.Parse(await refresh.Content.ReadAsStringAsync());
        Assert.Equal("unchanged", response.RootElement.GetProperty("status").GetString());

        using var after = JsonDocument.Parse(await client.GetStringAsync($"/api/plugins/{pluginId}"));
        Assert.Equal(updatedAt, after.RootElement.GetProperty("updatedAt").GetString());
        Assert.Equal(DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd"), after.RootElement.GetProperty("lastCheckedDate").GetString());
    }

    [Fact]
    public async Task UnsupportedSourceHostReturns422WithoutChangingCatalogData()
    {
        await using var factory = new VersionRefreshApiFactory(null);
        using var client = factory.CreateClient();
        var pluginId = await CreatePluginAsync(client, "1.2.0", new DateOnly(2026, 10, 1));
        await CreateSourceAsync(client, pluginId);

        using var refresh = await client.PostAsync($"/api/plugins/{pluginId}/version/refresh", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refresh.StatusCode);
        using var problem = JsonDocument.Parse(await refresh.Content.ReadAsStringAsync());
        Assert.Equal("version_provider_not_supported", problem.RootElement.GetProperty("code").GetString());

        using var details = JsonDocument.Parse(await client.GetStringAsync($"/api/plugins/{pluginId}"));
        Assert.Equal("1.2.0", details.RootElement.GetProperty("currentKnownVersion").GetString());
        Assert.Equal("2026-10-01", details.RootElement.GetProperty("lastPublishedDate").GetString());
        Assert.Equal("0001-01-01", details.RootElement.GetProperty("lastCheckedDate").GetString());
    }

    [Fact]
    public async Task ApplicationStartsWithNoVersionProviders()
    {
        await using var factory = new VersionRefreshApiFactory(null);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<Guid> CreatePluginAsync(
        HttpClient client,
        string currentKnownVersion,
        DateOnly lastPublishedDate)
    {
        using var response = await client.PostAsJsonAsync("/api/plugins", new
        {
            name = $"Version Refresh {Guid.NewGuid():N}",
            currentKnownVersion,
            lastPublishedDate
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task CreateSourceAsync(HttpClient client, Guid pluginId)
    {
        using var source = await client.PostAsJsonAsync($"/api/plugins/{pluginId}/sources", new
        {
            url = "https://github.com/example/plugin"
        });
        Assert.Equal(HttpStatusCode.Created, source.StatusCode);
    }

    private sealed class FakeVersionProvider(
        string supportedHost,
        PluginVersionInfo? result) : IVersionProvider
    {
        public bool CanHandle(Uri sourceUrl) =>
            string.Equals(sourceUrl.Host, supportedHost, StringComparison.OrdinalIgnoreCase);

        public Task<PluginVersionInfo?> GetLatestAsync(
            string pluginName,
            string sourceUrl,
            CancellationToken cancellationToken) =>
            Task.FromResult(result);
    }

    internal sealed class VersionRefreshApiFactory(IVersionProvider? provider) : WebApplicationFactory<Program>
    {
        private readonly string _databaseName = $"version-refresh-{Guid.NewGuid():N}";
        private readonly string _mediaRoot = Path.Combine(Path.GetTempPath(), $"plugin-catalog-version-refresh-{Guid.NewGuid():N}");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            Directory.CreateDirectory(_mediaRoot);

            builder.ConfigureAppConfiguration((_, configurationBuilder) =>
                configurationBuilder.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["MediaStorage:Provider"] = "Local",
                    ["MediaStorage:RootPath"] = _mediaRoot
                }));

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<PluginCatalogDbContext>>();
                services.RemoveAll<DbContextOptions>();
                services.RemoveAll<IDbContextOptionsConfiguration<PluginCatalogDbContext>>();
                services.RemoveAll<PluginCatalogDbContext>();
                services.AddDbContext<PluginCatalogDbContext>(options =>
                    options.UseInMemoryDatabase(_databaseName));

                if (provider is not null)
                {
                    services.RemoveAll<IVersionProvider>();
                    services.AddScoped<IVersionProvider>(_ => provider);
                }
                else
                {
                    services.RemoveAll<IVersionProvider>();
                }
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing && Directory.Exists(_mediaRoot))
            {
                Directory.Delete(_mediaRoot, recursive: true);
            }
        }
    }
}
