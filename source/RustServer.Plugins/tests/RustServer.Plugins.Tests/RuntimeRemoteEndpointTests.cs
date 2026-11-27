using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RustServer.Plugins.Features.PluginManagement.Guards;
using RustServer.Plugins.Features.PluginManagement.RemoteServices;
using RustServer.Plugins.Features.PluginManagement.Runtime;
using Xunit;

namespace RustServer.Plugins.Tests;

public sealed class RuntimeRemoteEndpointTests
{
    [Fact]
    public async Task RemoteClientsUseConfiguredPathsWithoutHardcodedRouteNames()
    {
        var transport = new CapturingHandler();
        using var client = new HttpClient(transport)
        {
            BaseAddress = new Uri("http://127.0.0.1:9999/")
        };
        var endpoints = Options.Create(new PluginRemoteEndpointOptions
        {
            ControlStatusPath = "custom/status",
            RconExecutePath = "custom/rcon"
        });
        var control = new ControlServerStatus(client, endpoints, NullLogger<ControlServerStatus>.Instance);
        var rcon = new HttpPluginRcon(client, endpoints, NullLogger<HttpPluginRcon>.Instance);

        var status = await control.GetAsync(CancellationToken.None);
        var response = await rcon.ExecuteAsync("oxide.unload ZoneManager", CancellationToken.None);

        Assert.True(status.IsRunning);
        Assert.True(status.IsReady);
        Assert.Equal("OK", response);
        Assert.Equal(
            ["GET /custom/status", "POST /custom/rcon"],
            transport.Requests);
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Requests.Add($"{request.Method.Method} {path}");
            object? result = path switch
            {
                "/custom/status" => new { isRunning = true, isReady = true },
                "/custom/rcon" => new { response = "OK" },
                _ => null
            };

            return Task.FromResult(result is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(result)
                });
        }
    }
}
