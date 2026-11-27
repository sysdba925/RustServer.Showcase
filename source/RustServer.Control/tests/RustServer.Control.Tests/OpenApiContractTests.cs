using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;

namespace RustServer.Control.Tests;

public sealed class OpenApiContractTests
{
    [Fact]
    public async Task Health_ReturnsOk()
    {
        using var factory = new ProductionApiFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health");

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task WipeActionSchema_UsesThePublishedStringWireValues()
    {
        using var factory = new ProductionApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi.json");

        response.EnsureSuccessStatusCode();

        var document = JsonNode.Parse(await response.Content.ReadAsStringAsync());
        var wipeAction = document?["components"]?["schemas"]?["WipeAction"]?.AsObject();

        Assert.NotNull(wipeAction);
        Assert.Equal("string", wipeAction["type"]?.GetValue<string>());
        Assert.Equal(
            ["keep", "delete", "transform"],
            wipeAction["enum"]?.AsArray().Select(value => value?.GetValue<string>()));
    }

    private sealed class ProductionApiFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.UseEnvironment(Environments.Production);
    }
}
