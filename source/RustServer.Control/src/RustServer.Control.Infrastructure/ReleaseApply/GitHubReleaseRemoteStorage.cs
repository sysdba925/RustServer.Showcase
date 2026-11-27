using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Infrastructure.ReleaseApply;

/// <summary>
/// Loads the manifest and independent Rust/Oxide assets from the same GitHub Release.
/// Repository, asset names and credentials come from ReleaseApplyOptions.
/// </summary>
public sealed class GitHubReleaseRemoteStorage : IReleaseRemoteStorage
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _client;
    private readonly ReleaseApplyOptions _options;

    public GitHubReleaseRemoteStorage(HttpClient client, ReleaseApplyOptions options)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);

        _client = client;
        _options = options;
    }

    public async Task<IReadOnlyList<ReleaseSummary>> ListReleasesAsync(
        CancellationToken cancellationToken = default)
    {
        _options.Validate();

        var requestPath = $"repos/{_options.Repository}/releases?per_page=100";
        var request = new HttpRequestMessage(HttpMethod.Get, requestPath);

        using var response = await SendAsync(request, cancellationToken);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);

        var releases = await JsonSerializer.DeserializeAsync<List<GitHubRelease>>(
            stream, JsonOptions, cancellationToken);

        if (releases is null)
        {
            throw new InvalidDataException(
                $"GitHub repository '{_options.Repository}' returned an empty release catalog.");
        }

        var summaries = new List<ReleaseSummary>();

        foreach (var release in releases)
        {
            if (release.Draft || release.Prerelease || string.IsNullOrWhiteSpace(release.TagName))
            {
                continue;
            }

            var title = release.Name;

            if (string.IsNullOrWhiteSpace(title))
            {
                title = release.TagName;
            }

            summaries.Add(new ReleaseSummary(release.TagName, title));
        }

        return summaries;
    }

    public async Task<ReleasePackage> GetReleaseAsync(
        string releaseId,
        CancellationToken cancellationToken = default)
    {
        _options.Validate();

        var release = await FetchReleaseAsync(releaseId, cancellationToken);
        if (release.Draft || release.Prerelease)
        {
            throw new InvalidDataException(
                $"Release '{releaseId}' is a draft or prerelease, not an applied published Release.");
        }

        var manifestAsset = FindAsset(release, _options.ManifestAsset);

        await using var stream = await OpenAssetAsync(manifestAsset.Id, cancellationToken);
        var manifest = await JsonSerializer.DeserializeAsync<ReleaseManifest>(
            stream, JsonOptions, cancellationToken);

        if (manifest is null)
        {
            throw new InvalidDataException(
                $"Release '{releaseId}' contains an empty manifest asset '{_options.ManifestAsset}'.");
        }

        if (manifest.FormatVersion != _options.FormatVersion ||
            !string.Equals(manifest.ReleaseId, release.TagName, StringComparison.Ordinal) ||
            !string.Equals(release.TagName, releaseId, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Manifest '{_options.ManifestAsset}' for release '{releaseId}' has format " +
                $"'{manifest.FormatVersion}', tag '{manifest.ReleaseId}'; expected format " +
                $"'{_options.FormatVersion}' and GitHub tag '{release.TagName}'.");
        }

        if (manifest.Rust is null || manifest.Oxide is null ||
            string.IsNullOrWhiteSpace(manifest.Rust.BuildId) ||
            string.IsNullOrWhiteSpace(manifest.Oxide.Version) ||
            manifest.Rust.Archive is null ||
            manifest.Oxide.Archive is null)
        {
            throw new InvalidDataException(
                $"Manifest '{_options.ManifestAsset}' for release '{releaseId}' is missing " +
                "Rust/Oxide versions or archive metadata.");
        }

        var rust = ToArchive(manifest.Rust.Archive, _options.RustAsset, release);
        var oxide = ToArchive(manifest.Oxide.Archive, _options.OxideAsset, release);

        return new ReleasePackage(
            releaseId, manifest.Rust.BuildId, manifest.Oxide.Version, rust, oxide);
    }

    public async Task<Stream> OpenArchiveAsync(
        string releaseId,
        ReleaseArchive archive,
        CancellationToken cancellationToken = default)
    {
        _options.Validate();
        ArgumentNullException.ThrowIfNull(archive);

        var release = await FetchReleaseAsync(releaseId, cancellationToken);
        var asset = FindAsset(release, archive.FileName);

        if (asset.Size != archive.SizeBytes)
        {
            throw new InvalidDataException(
                $"Asset '{archive.FileName}' in GitHub release '{releaseId}' has size " +
                $"'{asset.Size}', while the manifest declares '{archive.SizeBytes}'.");
        }

        return await OpenAssetAsync(asset.Id, cancellationToken);
    }

    private async Task<GitHubRelease> FetchReleaseAsync(
        string releaseId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(releaseId);

        var encodedTag = Uri.EscapeDataString(releaseId);
        var requestPath = $"repos/{_options.Repository}/releases/tags/{encodedTag}";
        var request = new HttpRequestMessage(HttpMethod.Get, requestPath);

        using var response = await SendAsync(request, cancellationToken);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var release = await JsonSerializer.DeserializeAsync<GitHubRelease>(
            stream, JsonOptions, cancellationToken);

        if (release is null)
        {
            throw new InvalidDataException(
                $"GitHub repository '{_options.Repository}' returned no metadata for release '{releaseId}'.");
        }

        return release;
    }

    private async Task<Stream> OpenAssetAsync(long assetId, CancellationToken cancellationToken)
    {
        var requestPath = $"repos/{_options.Repository}/releases/assets/{assetId}";
        var request = new HttpRequestMessage(HttpMethod.Get, requestPath);

        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/octet-stream"));

        var response = await SendAsync(request, cancellationToken);

        try
        {
            var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            return new ResponseOwnedStream(stream, response);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        using (request)
        {
            var token = ReadToken();

            if (!string.IsNullOrWhiteSpace(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            var response = await _client.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var status = response.StatusCode;
                var requestPath = request.RequestUri?.ToString() ?? "(unknown GitHub endpoint)";
                response.Dispose();

                throw new HttpRequestException(
                    $"GitHub Release request '{requestPath}' in repository '{_options.Repository}' " +
                    $"returned HTTP {(int)status} ({status}).",
                    inner: null,
                    statusCode: status);
            }

            return response;
        }
    }

    private string ReadToken()
    {
        if (string.IsNullOrWhiteSpace(_options.TokenFile))
        {
            return string.Empty;
        }

        try
        {
            var token = File.ReadAllText(_options.TokenFile);
            return token.Trim();
        }
        catch (IOException exception)
        {
            throw new IOException(
                $"Failed to load Release Apply GitHub token from '{_options.TokenFile}'.",
                exception);
        }
    }

    private GitHubAsset FindAsset(GitHubRelease release, string name)
    {
        var assets = release.Assets;

        if (assets is null)
        {
            throw new InvalidDataException(
                $"GitHub release '{release.TagName}' in repository '{_options.Repository}' " +
                "has no attached assets.");
        }

        var matches = assets.Where(asset => asset.Name == name).ToArray();

        if (matches.Length != 1 || matches[0].Id <= 0)
        {
            throw new InvalidDataException(
                $"GitHub release '{release.TagName}' must contain exactly one asset named '{name}'. " +
                $"Found '{matches.Length}'.");
        }

        return matches[0];
    }

    private ReleaseArchive ToArchive(
        ReleaseManifestArchive metadata,
        string expectedName,
        GitHubRelease release)
    {
        if (!string.Equals(metadata.FileName, expectedName, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Manifest in release '{release.TagName}' declares archive '{metadata.FileName}' " +
                $"instead of configured asset '{expectedName}'.");
        }

        var asset = FindAsset(release, expectedName);
        var validHash = metadata.Sha256 is not null &&
            metadata.Sha256.Length == 64 &&
            metadata.Sha256.All(char.IsAsciiHexDigit);

        if (metadata.SizeBytes <= 0 || asset.Size != metadata.SizeBytes || !validHash)
        {
            throw new InvalidDataException(
                $"Invalid archive '{expectedName}' in release '{release.TagName}': " +
                $"manifest size '{metadata.SizeBytes}', GitHub size '{asset.Size}', " +
                $"SHA-256 '{metadata.Sha256}'.");
        }

        return new ReleaseArchive(metadata.FileName, metadata.Sha256!, metadata.SizeBytes);
    }

    private sealed record GitHubAsset(long Id, string? Name, long Size);

    private sealed class GitHubRelease
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; init; }
        public string? Name { get; init; }
        public bool Draft { get; init; }
        public bool Prerelease { get; init; }
        public List<GitHubAsset>? Assets { get; init; }
    }

    private sealed class ReleaseManifest
    {
        public int FormatVersion { get; init; }
        public string? ReleaseId { get; init; }
        public RustManifest? Rust { get; init; }
        public OxideManifest? Oxide { get; init; }
    }

    private sealed class RustManifest
    {
        public string? BuildId { get; init; }
        public ReleaseManifestArchive? Archive { get; init; }
    }

    private sealed class OxideManifest
    {
        public string? Version { get; init; }
        public ReleaseManifestArchive? Archive { get; init; }
    }

    private sealed class ReleaseManifestArchive
    {
        public string FileName { get; init; } = string.Empty;
        public string? Sha256 { get; init; }
        public long SizeBytes { get; init; }
    }

    private sealed class ResponseOwnedStream : Stream
    {
        private readonly Stream _inner;
        private readonly HttpResponseMessage _response;

        public ResponseOwnedStream(Stream inner, HttpResponseMessage response)
        {
            _inner = inner;
            _response = response;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
            _inner.Flush();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return _inner.Read(buffer, offset, count);
        }

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            return _inner.ReadAsync(buffer, cancellationToken);
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
                _response.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await _inner.DisposeAsync();
            _response.Dispose();
            await base.DisposeAsync();
        }
    }
}
