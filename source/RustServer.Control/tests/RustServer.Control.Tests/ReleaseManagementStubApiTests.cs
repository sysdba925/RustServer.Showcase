using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;

namespace RustServer.Control.Tests;

public sealed class ReleaseManagementStubApiTests
{
    public static TheoryData<HttpMethod, string> Routes => new()
    {
        { HttpMethod.Delete, "/api/releases/example" },
        { HttpMethod.Post, "/api/releases/delete" },


    };

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ReleaseRoutes_ArePresentButNeverExecuteOperations(HttpMethod method, string path)
    {
        using var factory = new StubApiFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(method, path);
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotImplemented, response.StatusCode);
    }

    private sealed class StubApiFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.UseEnvironment(Environments.Production);
    }
}
