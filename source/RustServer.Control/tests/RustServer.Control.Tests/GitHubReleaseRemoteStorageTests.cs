using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Tests;

public sealed class GitHubReleaseRemoteStorageTests
{
    [Fact]
    public async Task ReadsPinnedRustOxidePairAndStreamsConfiguredAssets()
    {
        var rustBytes = Encoding.UTF8.GetBytes("rust-archive");
        var oxideBytes = Encoding.UTF8.GetBytes("oxide-archive");
        var rustHash = Convert.ToHexString(SHA256.HashData(rustBytes));
        var oxideHash = Convert.ToHexString(SHA256.HashData(oxideBytes));
        var manifest = JsonSerializer.Serialize(new
        {
            formatVersion = 1,
            releaseId = "tag-1",
            rust = new { buildId = "321", archive = new
                { fileName = "vanilla.zip", sha256 = rustHash, sizeBytes = rustBytes.Length } },
            oxide = new { version = "oxy", archive = new
                { fileName = "plugin.zip", sha256 = oxideHash, sizeBytes = oxideBytes.Length } }
        });
        var release = JsonSerializer.Serialize(new
        {
            tag_name = "tag-1",
            name = "Test Release",
            draft = false,
            prerelease = false,
            assets = new[]
            {
                new { id = 10, name = "manifest.json", size = Encoding.UTF8.GetByteCount(manifest) },
                new { id = 11, name = "vanilla.zip", size = rustBytes.Length },
                new { id = 12, name = "plugin.zip", size = oxideBytes.Length }
            }
        });

        using var http = new HttpClient(new RoutingHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/releases/tags/tag-1", StringComparison.Ordinal))
                return JsonResponse(release);
            if (path.EndsWith("/releases/assets/10", StringComparison.Ordinal))
                return BytesResponse(Encoding.UTF8.GetBytes(manifest));
            if (path.EndsWith("/releases/assets/11", StringComparison.Ordinal))
                return BytesResponse(rustBytes);
            if (path.EndsWith("/releases/assets/12", StringComparison.Ordinal))
                return BytesResponse(oxideBytes);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }))
        {
            BaseAddress = new Uri("https://api.github.com/")
        };

        var prefix = Path.Combine(Path.GetTempPath(), "github-release-test-" + Guid.NewGuid().ToString("N"));
        var options = new ReleaseApplyOptions
        {
            Repository = "example/releases",
            RuntimeRoot = Path.Combine(prefix, "runtime"),
            CacheRoot = Path.Combine(prefix, "cache"),
            WorkspaceRoot = Path.Combine(prefix, "workspace"),
            StateRoot = Path.Combine(prefix, "state"),
                ProtectedPathsFile = ProtectedPathsTestPolicy.Create(prefix),
            RustAsset = "vanilla.zip",
            OxideAsset = "plugin.zip"
        };

        var provider = new GitHubReleaseRemoteStorage(http, options);
        var pair = await provider.GetReleaseAsync("tag-1");

        Assert.Equal("tag-1", pair.ReleaseId);
        Assert.Equal("321", pair.RustBuildId);
        Assert.Equal("oxy", pair.OxideVersion);
        Assert.Equal("vanilla.zip", pair.RustArchive.FileName);
        Assert.Equal(rustHash, pair.RustArchive.Sha256);

        await using var input = await provider.OpenArchiveAsync(pair.ReleaseId, pair.RustArchive);
        using var output = new MemoryStream();
        await input.CopyToAsync(output);
        Assert.Equal(rustBytes, output.ToArray());
    }

    private static HttpResponseMessage JsonResponse(string text) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(text, Encoding.UTF8, "application/json")
    };

    private static HttpResponseMessage BytesResponse(byte[] bytes) => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(bytes)
    };

    private sealed class RoutingHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _route;

        public RoutingHandler(Func<HttpRequestMessage, HttpResponseMessage> route)
        {
            ArgumentNullException.ThrowIfNull(route);

            _route = route;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var response = _route(request);
            return Task.FromResult(response);
        }
    }
}
