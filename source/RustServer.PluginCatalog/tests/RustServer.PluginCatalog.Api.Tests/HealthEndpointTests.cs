using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RustServer.PluginCatalog.Api.Infrastructure.Persistence.PostgreSql;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Hosting;
using System.Net;

namespace RustServer.PluginCatalog.Api.Tests;

public sealed class HealthEndpointTests(CatalogApiFactory factory)
    : IClassFixture<CatalogApiFactory>
{
    [Fact]
    public async Task GetHealth_ReturnsOk()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetHealthReady_ReturnsServiceUnavailableWhenDependenciesAreUnavailable()
    {
        using var unavailableFactory = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["MediaStorage:RootPath"] = Path.Combine(
                        Path.GetTempPath(), $"catalog-missing-media-{Guid.NewGuid():N}")
                })));
        using var client = unavailableFactory.CreateClient();

        using var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task GetHealthReady_ReturnsOkWhenDatabaseAndMediaRootAreUsable()
    {
        using var readinessFactory = new CatalogApiFactory();
        using var client = readinessFactory.CreateClient();

        using var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task StartupEnsuresSchema()
    {
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PluginCatalogDbContext>();
        Assert.False(await db.Database.EnsureCreatedAsync());
    }

    [Fact]
    public async Task DevelopmentOpenApi_DescribesProblemDetailsCode()
    {
        using var developmentFactory = factory.WithWebHostBuilder(builder =>
            builder.UseEnvironment("Development"));
        using var client = developmentFactory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json");
        var document = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"code\"", document, StringComparison.Ordinal);
        Assert.Contains("\"sourceDescription\"", document, StringComparison.Ordinal);
        Assert.Contains("\"currency\"", document, StringComparison.Ordinal);
        Assert.Contains("/api/tags", document, StringComparison.Ordinal);
        Assert.Contains("/api/folders", document, StringComparison.Ordinal);
        Assert.Contains("\"tagId\"", document, StringComparison.Ordinal);
        Assert.Contains("\"folderId\"", document, StringComparison.Ordinal);
    }
}
