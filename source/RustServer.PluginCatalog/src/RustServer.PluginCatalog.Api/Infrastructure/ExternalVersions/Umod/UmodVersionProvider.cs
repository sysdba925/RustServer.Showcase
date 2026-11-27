using Microsoft.Extensions.Logging;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.Umod;

public sealed class UmodVersionProvider : IVersionProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient;
    private readonly ILogger<UmodVersionProvider> _logger;
    private readonly UmodVersionOptions _options;
    private readonly Uri _baseUri;

    public UmodVersionProvider(
        HttpClient httpClient,
        IOptions<UmodVersionOptions> options,
        ILogger<UmodVersionProvider> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
        _options = options.Value;
        _baseUri = new Uri(_options.BaseUrl);
    }

    public bool CanHandle(Uri sourceUrl) => TryGetSlug(sourceUrl, out _, out _);

    public async Task<PluginVersionInfo?> GetLatestAsync(
        string pluginName,
        string sourceUrl,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryBuildRequestUri(sourceUrl, out var requestUri))
        {
            return null;
        }

        return await FetchLatestVersionAsync(requestUri, cancellationToken);
    }

    private bool TryBuildRequestUri(string sourceUrl, out Uri requestUri)
    {
        requestUri = null!;

        if (!TryReadSourceSlug(sourceUrl, out var slug, out var pathTemplate))
        {
            return false;
        }

        requestUri = BuildLatestVersionUri(slug, pathTemplate);
        return true;
    }

    private bool TryReadSourceSlug(string sourceUrl, out string slug, out string pathTemplate)
    {
        slug = string.Empty;
        pathTemplate = string.Empty;
        return Uri.TryCreate(sourceUrl, UriKind.Absolute, out var sourceUri)
            && TryGetSlug(sourceUri, out slug, out pathTemplate);
    }

    private Uri BuildLatestVersionUri(string slug, string pathTemplate)
    {
        var path = pathTemplate.Replace("{slug}", slug, StringComparison.Ordinal);
        return new Uri(_baseUri, path);
    }

    private async Task<PluginVersionInfo> FetchLatestVersionAsync(
        Uri requestUri,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));

        try
        {
            return await RequestLatestVersionAsync(requestUri, timeout.Token);
        }
        catch (HttpRequestException exception)
        {
            throw WrapUnavailable("Request failed", exception, requestUri);
        }
        catch (IOException exception)
        {
            throw WrapUnavailable("Response could not be read", exception, requestUri);
        }
        catch (JsonException exception)
        {
            throw WrapUnavailable("Invalid JSON response", exception, requestUri);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw WrapUnavailable("Request timed out", exception, requestUri);
        }
    }

    private VersionProviderOperationException WrapUnavailable(
        string message, Exception exception, Uri requestUri)
    {
        var detail = ExternalVersionResponseDiagnostics.DescribeRequest(
            "uMod", requestUri, $"{message}: {exception.Message}");
        _logger.LogWarning(exception, "{Detail}", detail);
        return new VersionProviderOperationException(
            CatalogFailures.UmodUnavailable(detail), exception);
    }

    private async Task<PluginVersionInfo> RequestLatestVersionAsync(
        Uri requestUri,
        CancellationToken cancellationToken)
    {
        using var response = await SendRequestAsync(requestUri, cancellationToken);
        await EnsureSuccessfulResponseAsync(response, requestUri, cancellationToken);
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is not null
            && !mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
            && !mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase))
        {
            var detail = await ExternalVersionResponseDiagnostics.DescribeAsync(
                "uMod", requestUri, response, "Expected a JSON release.", cancellationToken);
            throw new VersionProviderOperationException(CatalogFailures.UmodUnavailable(detail));
        }

        return await ReadVersionInfoAsync(response, requestUri, cancellationToken);
    }

    private async Task<HttpResponseMessage> SendRequestAsync(
        Uri requestUri,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.ParseAdd("RustServer.PluginCatalog/1.0");

        return await _httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
    }

    private async Task EnsureSuccessfulResponseAsync(
        HttpResponseMessage response, Uri requestUri,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var detail = await ExternalVersionResponseDiagnostics.DescribeAsync(
            "uMod", requestUri, response, "Upstream HTTP failure.", cancellationToken);
        _logger.LogWarning("{UpstreamDetail}", detail);
        throw CreateHttpFailure(response.StatusCode, detail);
    }

    private static VersionProviderOperationException CreateHttpFailure(
        HttpStatusCode statusCode,
        string detail) =>
        new(statusCode == HttpStatusCode.NotFound
            ? CatalogFailures.UmodPluginNotFound(detail)
            : CatalogFailures.UmodUnavailable(detail));

    private static async Task<PluginVersionInfo> ReadVersionInfoAsync(
        HttpResponseMessage response, Uri requestUri,
        CancellationToken cancellationToken)
    {
        var release = await ReadLatestReleaseAsync(response, cancellationToken);
        return ToVersionInfo(release, response, requestUri);
    }

    private static async Task<UmodLatestRelease?> ReadLatestReleaseAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonSerializer.DeserializeAsync<UmodLatestRelease>(
            stream, JsonOptions, cancellationToken);
    }

    private static PluginVersionInfo ToVersionInfo(
        UmodLatestRelease? release, HttpResponseMessage response, Uri requestUri)
    {
        var version = release?.Version?.Trim();
        if (string.IsNullOrWhiteSpace(version))
        {
            throw new VersionProviderOperationException(
                CatalogFailures.UmodUnavailable(ExternalVersionResponseDiagnostics.Describe(
                    "uMod", requestUri, response, "Release has no usable version.")));
        }

        return new PluginVersionInfo(version, ParsePublicationDate(release!.CreatedAtAtom));
    }

    private static DateOnly? ParsePublicationDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)
            || !DateTimeOffset.TryParse(
                value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var updatedAt))
        {
            return null;
        }

        return DateOnly.FromDateTime(updatedAt.UtcDateTime);
    }

    private bool TryGetSlug(Uri sourceUrl, out string slug, out string pathTemplate)
    {
        slug = string.Empty;
        pathTemplate = string.Empty;
        if (!IsSupportedSourceHost(sourceUrl))
        {
            return false;
        }

        string candidate;
        if (TryExtractSlug(sourceUrl, _options.SourcePathPrefix, out candidate))
        {
            pathTemplate = _options.LatestVersionPathTemplate;
        }
        else if (TryExtractSlug(sourceUrl, _options.ExtensionSourcePathPrefix, out candidate))
        {
            pathTemplate = _options.ExtensionLatestVersionPathTemplate;
        }
        else
        {
            return false;
        }

        slug = candidate.ToLowerInvariant();
        return true;
    }

    private bool IsSupportedSourceHost(Uri sourceUrl) =>
        sourceUrl.IsAbsoluteUri
        && (sourceUrl.Scheme == Uri.UriSchemeHttp || sourceUrl.Scheme == Uri.UriSchemeHttps)
        && (sourceUrl.Host == _baseUri.Host || sourceUrl.Host == "www." + _baseUri.Host)
        && (sourceUrl.IsDefaultPort || sourceUrl.Port == _baseUri.Port);

    private static bool TryExtractSlug(Uri sourceUrl, string sourcePathPrefix, out string slug)
    {
        slug = string.Empty;

        var prefix = sourcePathPrefix.Trim('/');
        var path = sourceUrl.GetComponents(UriComponents.Path, UriFormat.Unescaped).Trim('/');
        if (!path.StartsWith(prefix + "/", StringComparison.Ordinal))
        {
            return false;
        }

        var candidate = path[(prefix.Length + 1)..];
        if (!IsValidSlug(candidate))
        {
            return false;
        }

        slug = candidate;
        return true;
    }

    private static bool IsValidSlug(string slug) =>
        slug.Length is >= 1 and <= 160
        && slug.All(character =>
            character is >= 'a' and <= 'z'
            || character is >= 'A' and <= 'Z'
            || character is >= '0' and <= '9'
            || character is '-' or '_');

    private sealed record UmodLatestRelease(
        string? Version,
        [property: JsonPropertyName("created_at_atom")] string? CreatedAtAtom);
}
