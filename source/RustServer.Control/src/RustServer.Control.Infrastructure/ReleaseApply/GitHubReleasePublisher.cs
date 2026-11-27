using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Infrastructure.ReleaseApply;

/// <summary>Creates one immutable GitHub Release and uploads its three verified assets.</summary>
public sealed class GitHubReleasePublisher(HttpClient client, ReleaseApplyOptions options)
{
    public sealed record Published(long Id, string Tag, Uri UploadEndpoint, DateTimeOffset? PublishedAt);

    public async Task<Published> CreateAsync(string tag, string name, CancellationToken token)
    {
        options.Validate();
        var credential = Token();

        using (var check = new HttpRequestMessage(HttpMethod.Get,
            $"repos/{options.Repository}/releases/tags/{Uri.EscapeDataString(tag)}"))
        using (var result = await SendAsync(check, credential, token))
        {
            if (result.StatusCode != HttpStatusCode.NotFound)
            {
                if (result.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException(
                        $"GitHub Release '{tag}' already exists. Reconcile publication; never overwrite.");
                }

                result.EnsureSuccessStatusCode();
            }
        }

        var payload = JsonSerializer.Serialize(new
        {
            tag_name = tag, name, body = "Verified Rust/Oxide pair published by RustServer.Control",
            draft = false, prerelease = false
        });
        using var create = new HttpRequestMessage(HttpMethod.Post,
            $"repos/{options.Repository}/releases")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        using var response = await SendAsync(create, credential, token);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        var data = document.RootElement;
        var id = data.GetProperty("id").GetInt64();
        var foundTag = data.GetProperty("tag_name").GetString();
        var uploadTemplate = data.GetProperty("upload_url").GetString();
        if (id <= 0 || !string.Equals(foundTag, tag, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(uploadTemplate))
        {
            throw new InvalidDataException("GitHub returned an invalid created Release identity.");
        }

        var upload = new Uri(uploadTemplate.Split('{')[0]);
        var expectedPath = $"/repos/{options.Repository}/releases/{id}/assets";
        if (upload.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(upload.Host, "uploads.github.com", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(upload.AbsolutePath, expectedPath, StringComparison.Ordinal) ||
            !string.IsNullOrEmpty(upload.Query))
        {
            throw new InvalidDataException("GitHub returned an unexpected Release upload endpoint.");
        }

        DateTimeOffset? published = null;
        if (data.TryGetProperty("published_at", out var date) &&
            date.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(date.GetString(), out var parsed))
        {
            published = parsed;
        }

        return new Published(id, tag, upload, published);
    }

    public async Task UploadAsync(
        Published published, string assetName, string filePath, CancellationToken token)
    {
        options.Validate();
        if (assetName != options.RustAsset &&
            assetName != options.OxideAsset && assetName != options.ManifestAsset)
        {
            throw new ArgumentException("Unexpected Release asset name.", nameof(assetName));
        }

        var upload = new UriBuilder(published.UploadEndpoint)
        {
            Query = "name=" + Uri.EscapeDataString(assetName)
        }.Uri;
        using var request = new HttpRequestMessage(HttpMethod.Post, upload);
        request.Content = new StreamContent(File.OpenRead(filePath));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(
            assetName == options.ManifestAsset ? "application/json" : "application/zip");
        using var response = await SendAsync(request, Token(), token);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        var asset = document.RootElement;
        if (asset.GetProperty("name").GetString() != assetName ||
            asset.GetProperty("size").GetInt64() != new FileInfo(filePath).Length ||
            asset.GetProperty("id").GetInt64() <= 0)
        {
            throw new InvalidDataException($"GitHub returned inconsistent uploaded asset '{assetName}'.");
        }
    }

    private string Token()
    {
        if (string.IsNullOrWhiteSpace(options.TokenFile))
        {
            throw new ArgumentException("ReleaseApply:TokenFile is required to publish GitHub Releases.");
        }

        var token = File.ReadAllText(options.TokenFile).Trim();
        if (string.IsNullOrEmpty(token))
        {
            throw new ArgumentException("The configured GitHub release publication token is empty.");
        }

        return token;
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, string credential, CancellationToken token)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
    }
}
