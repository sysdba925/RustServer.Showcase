using System.Net;
using System.Text;
using RustServer.Control.Application.Permissions;
using RustServer.Control.Infrastructure.Permissions;

namespace RustServer.Control.Tests.Permissions;

public sealed class AuthPermissionsHttpClientTests
{
    [Fact]
    public async Task ReadAsync_ParsesExactContractWithoutAuthentication()
    {
        string? path = null;
        using var http = new HttpClient(new StubHandler(request =>
        {
            Assert.Empty(request.Headers);
            Assert.Equal(15286, request.RequestUri!.Port);
            path = request.RequestUri!.AbsolutePath;
            return Json(HttpStatusCode.OK,
                """{"users":[{"userId":"a","userName":"Alice","steamId64":"76561198123456789","role":"Admin"},{"userId":"b","userName":"Bob","steamId64":null,"role":"Moderator"}]}""");
        }));
        var adapter = new AuthPermissionsHttpClient(http, Configured());
        var users = (await adapter.ReadAsync(default)).Users;
        Assert.Equal("/api/internal/server-permissions", path);
        Assert.Equal(2, users.Count);
        Assert.Equal("Admin", users[0].Role);
        Assert.Null(users[1].SteamId64);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task ReadAsync_AuthErrorsNeverReturnPartialRoster(HttpStatusCode status)
    {
        using var http = new HttpClient(new StubHandler(_ => Json(status, "untrusted response")));
        var error = await Assert.ThrowsAsync<PermissionsException>(() =>
            new AuthPermissionsHttpClient(http, Configured()).ReadAsync(default));
        Assert.Equal(503, error.StatusCode);
        Assert.DoesNotContain("untrusted", error.Message);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"users":null}""")]
    [InlineData("""{"users":[{"userId":"a","userName":"A","steamId64":"76561198123456789","role":"Player"}]}""")]
    [InlineData("""{"users":[{"userId":"a","userName":"A","steamId64":"76561198123456789","role":"Admin"},{"userId":"a","userName":"A","steamId64":"76561198123456789","role":"Admin"}]}""")]
    public async Task ReadAsync_RejectsIncompleteOrInvalidAuthPayload(string payload)
    {
        using var http = new HttpClient(new StubHandler(_ => Json(HttpStatusCode.OK, payload)));
        var error = await Assert.ThrowsAsync<PermissionsException>(() =>
            new AuthPermissionsHttpClient(http, Configured()).ReadAsync(default));
        Assert.Equal(502, error.StatusCode);
        Assert.Equal("invalidAuthResponse", error.Code);
    }

    private static ServerPermissionsOptions Configured() => new()
    {
        AuthBaseUrl = "http://127.0.0.1:15286"
    };

    private static HttpResponseMessage Json(HttpStatusCode status, string payload) => new(status)
    {
        Content = new StringContent(payload, Encoding.UTF8, "application/json")
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
