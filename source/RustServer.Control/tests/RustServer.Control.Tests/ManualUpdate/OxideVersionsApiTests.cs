using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RustServer.Control.Api.Releases.ManualUpdate;
using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Tests.ManualUpdate;

public sealed class OxideVersionsApiTests
{
    [Fact]
    public async Task ListsPublishedVersionsNewestFirstWithDeclaredRustClientAndLinuxAsset()
    {
        var checksum = new string('a', 64);
        var handler = new FakeGitHubHandler($$"""
            [
              {
                "id": 72, "tag_name": "2.0.7830", "name": "Older Oxide",
                "body": "Patch for October Rust update (2634.289.1)",
                "published_at": "2026-10-13T09:51:00Z",
                "html_url": "https://github.com/OxideMod/Oxide.Rust/releases/tag/2.0.7830",
                "draft": false, "prerelease": true, "assets": []
              },
              {
                "id": 83, "tag_name": "2.0.7839", "name": "Oxide 2.0.7839",
                "body": "## Changes\n* Patch for October 22nd Rust update (2635.289.1)",
                "published_at": "2026-10-22T18:02:00Z",
                "html_url": "https://github.com/OxideMod/Oxide.Rust/releases/tag/2.0.7839",
                "draft": false, "prerelease": false,
                "assets": [
                  {
                    "name": "Oxide.Rust-linux.zip",
                    "browser_download_url": "https://github.com/OxideMod/Oxide.Rust/releases/download/2.0.7839/Oxide.Rust-linux.zip",
                    "size": 4096,
                    "digest": "sha256:{{checksum}}"
                  }
                ]
              }
            ]
            """);
        using var factory = new VersionsFactory(handler);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/releases/management/oxide/versions");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var versions = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsArray();

        Assert.Equal(2, versions.Count);
        var latest = versions[0]!;
        Assert.Equal(83, latest["releaseId"]!.GetValue<long>());
        Assert.Equal("2.0.7839", latest["tagName"]!.GetValue<string>());
        Assert.Equal("Oxide 2.0.7839", latest["releaseName"]!.GetValue<string>());
        Assert.Contains("2635.289.1", latest["releaseNotes"]!.GetValue<string>());
        Assert.Equal("2635.289.1", latest["supportedClientVersion"]!.GetValue<string>());
        Assert.Equal("Declared", latest["compatibilityStatus"]!.GetValue<string>());
        Assert.Equal("releaseNotes", latest["compatibilityInformationSource"]!.GetValue<string>());
        Assert.Equal("Oxide.Rust-linux.zip", latest["linuxArchiveName"]!.GetValue<string>());
        Assert.Equal(4096, latest["linuxArchiveSize"]!.GetValue<long>());
        Assert.Equal("sha256:" + checksum, latest["linuxArchiveChecksum"]!.GetValue<string>());
        Assert.True(latest["linuxArchiveAvailable"]!.GetValue<bool>());
        Assert.False(latest["prerelease"]!.GetValue<bool>());
        Assert.Equal("2.0.7830", versions[1]!["tagName"]!.GetValue<string>());
        Assert.True(versions[1]!["prerelease"]!.GetValue<bool>());
        Assert.Equal(1, handler.CallCount);
        Assert.Contains("per_page=2", handler.RequestUri!.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingRustClientMetadataAndLinuxAssetRemainUnknownAndUnavailable()
    {
        var handler = new FakeGitHubHandler("""
            [
              {
                "id": 84, "tag_name": "2.0.7840", "name": "Oxide 2.0.7840",
                "body": "Maintenance changes, no Rust client version published.",
                "published_at": "2026-11-01T12:00:00Z",
                "html_url": "https://github.com/OxideMod/Oxide.Rust/releases/tag/2.0.7840",
                "draft": false, "prerelease": false,
                "assets": [{ "name": "Oxide.Rust-windows.zip", "size": 123 }]
              }
            ]
            """);
        using var factory = new VersionsFactory(handler);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/releases/management/oxide/versions");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var version = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsArray()[0]!;

        Assert.Null(version["supportedClientVersion"]);
        Assert.Equal("Unknown", version["compatibilityStatus"]!.GetValue<string>());
        Assert.Null(version["compatibilityInformationSource"]);
        Assert.Equal("Maintenance changes, no Rust client version published.",
            version["releaseNotes"]!.GetValue<string>());
        Assert.False(version["linuxArchiveAvailable"]!.GetValue<bool>());
        Assert.Null(version["linuxArchiveDownloadUrl"]);
        Assert.Null(version["linuxArchiveSize"]);
        Assert.Null(version["linuxArchiveChecksum"]);
        Assert.Equal(1, handler.CallCount);
    }

    private sealed class VersionsFactory(FakeGitHubHandler handler) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Production);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(new OxideUpdateOptions
                {
                    ReleasesApiUrl = "https://api.example.test/oxide/releases",
                    LinuxAssetName = "Oxide.Rust-linux.zip",
                    MaxVersions = 2,
                    RequestTimeoutSeconds = 5
                });
                services.AddHttpClient<OxideReleaseVersionsService>()
                    .ConfigurePrimaryHttpMessageHandler(() => handler);
            });
        }
    }

    private sealed class FakeGitHubHandler(string json) : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        public Uri? RequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            RequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }
}
