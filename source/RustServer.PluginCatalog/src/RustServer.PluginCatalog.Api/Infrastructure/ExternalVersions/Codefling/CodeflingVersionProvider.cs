using Microsoft.AspNetCore.WebUtilities;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;
using System.Net.Http.Headers;
using System.Text.Json;

namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.Codefling;

public sealed class CodeflingVersionProvider : IVersionProvider
{
    private const string CategoryParameter = "category";
    private const string TitleParameter = "title";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient;
    private readonly ILogger<CodeflingVersionProvider> _logger;
    private readonly CodeflingVersionOptions _options;
    private readonly Uri _databaseEndpoint;
    private readonly string _canonicalHost;

    public CodeflingVersionProvider(
        HttpClient httpClient,
        IOptions<CodeflingVersionOptions> options,
        ILogger<CodeflingVersionProvider> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
        _options = options.Value;

        var baseUri = new Uri(_options.BaseUrl);
        _databaseEndpoint = new Uri(baseUri, _options.DatabasePath);
        _canonicalHost = baseUri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
            ? baseUri.Host[4..]
            : baseUri.Host;
    }

    public bool CanHandle(Uri sourceUrl) =>
        TryGetCanonicalResourceUrl(sourceUrl, out _, out _);

    public async Task<PluginVersionInfo?> GetLatestAsync(
        string pluginName,
        string sourceUrl,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryBuildLookupRequest(pluginName, sourceUrl, out var requestUri, out var canonicalUrl))
        {
            return null;
        }

        return await FetchLatestVersionAsync(requestUri, pluginName, canonicalUrl, cancellationToken);
    }

    private bool TryBuildLookupRequest(
        string pluginName,
        string sourceUrl,
        out Uri requestUri,
        out string canonicalUrl)
    {
        requestUri = null!;
        canonicalUrl = string.Empty;

        if (string.IsNullOrWhiteSpace(pluginName)
            || string.IsNullOrWhiteSpace(sourceUrl)
            || !Uri.TryCreate(sourceUrl, UriKind.Absolute, out var sourceUri)
            || !TryGetCanonicalResourceUrl(sourceUri, out canonicalUrl, out var categoryId))
        {
            return false;
        }

        requestUri = BuildLookupUri(pluginName, categoryId);
        return true;
    }

    private Uri BuildLookupUri(string pluginName, string categoryId) =>
        new(QueryHelpers.AddQueryString(
            _databaseEndpoint.AbsoluteUri,
            new Dictionary<string, string?>
            {
                [CategoryParameter] = categoryId,
                [TitleParameter] = pluginName
            }));

    private async Task<PluginVersionInfo> FetchLatestVersionAsync(
        Uri requestUri,
        string pluginName,
        string canonicalUrl,
        CancellationToken cancellationToken)
    {
        var resources = await FetchResourcesAsync(requestUri, cancellationToken);
        return ResolveVersionInfo(resources, pluginName, canonicalUrl, requestUri);
    }

    private async Task<CodeflingResource[]> FetchResourcesAsync(
        Uri requestUri,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));

        try
        {
            return await RequestResourcesAsync(requestUri, timeout.Token);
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
            "Codefling", requestUri, $"{message}: {exception.Message}");
        _logger.LogWarning(exception, "{Detail}", detail);
        return new VersionProviderOperationException(
            CatalogFailures.CodeflingUnavailable(detail), exception);
    }

    private async Task<CodeflingResource[]> RequestResourcesAsync(
        Uri requestUri,
        CancellationToken cancellationToken)
    {
        using var response = await SendRequestAsync(requestUri, cancellationToken);
        await EnsureSuccessfulResponseAsync(response, requestUri, cancellationToken);
        return await ReadResourcesAsync(response, requestUri, cancellationToken);
    }

    private async Task<HttpResponseMessage> SendRequestAsync(
        Uri requestUri,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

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
            "Codefling", requestUri, response, "Upstream HTTP failure.", cancellationToken);
        _logger.LogWarning("{UpstreamDetail}", detail);
        throw new VersionProviderOperationException(CatalogFailures.CodeflingUnavailable(detail));
    }

    private static async Task<CodeflingResource[]> ReadResourcesAsync(
        HttpResponseMessage response, Uri requestUri,
        CancellationToken cancellationToken)
    {
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is not null
            && !mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
            && !mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase))
        {
            var detail = await ExternalVersionResponseDiagnostics.DescribeAsync(
                "Codefling", requestUri, response, "Expected JSON resource list.", cancellationToken);
            throw new VersionProviderOperationException(CatalogFailures.CodeflingUnavailable(detail));
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var resources = await JsonSerializer.DeserializeAsync<CodeflingResource[]>(
            stream, JsonOptions, cancellationToken);

        return resources ?? throw new VersionProviderOperationException(
            CatalogFailures.CodeflingUnavailable(ExternalVersionResponseDiagnostics.Describe(
                "Codefling", requestUri, response, "Empty JSON resource list.")));
    }

    private PluginVersionInfo ResolveVersionInfo(
        IEnumerable<CodeflingResource> resources,
        string pluginName,
        string canonicalUrl, Uri requestUri)
    {
        var resource = FindMatchingResource(resources, pluginName, canonicalUrl);
        if (resource is null)
        {
            var failure = CatalogFailures.CodeflingPluginNotFound();
            throw new VersionProviderOperationException(failure with
            {
                Detail = failure.Detail + " " + ExternalVersionResponseDiagnostics.DescribeRequest(
                    "Codefling", requestUri, "No exact title and source URL match.")
            });
        }

        var versionInfo = ToPluginVersionInfo(resource);
        if (versionInfo is not null)
        {
            return versionInfo;
        }

        _logger.LogWarning("Codefling lookup returned a matching resource without a usable version.");
        throw new VersionProviderOperationException(
            CatalogFailures.CodeflingUnavailable(
                ExternalVersionResponseDiagnostics.DescribeRequest(
                    "Codefling", requestUri, "Matching resource had no usable version.")));
    }

    private CodeflingResource? FindMatchingResource(
        IEnumerable<CodeflingResource> resources,
        string pluginName,
        string canonicalUrl) =>
        resources.FirstOrDefault(resource => IsMatchingResource(resource, pluginName, canonicalUrl));

    private bool IsMatchingResource(
        CodeflingResource resource,
        string pluginName,
        string canonicalUrl) =>
        string.Equals(resource.Title, pluginName, StringComparison.Ordinal)
        && resource.Url is not null
        && Uri.TryCreate(resource.Url, UriKind.Absolute, out var resourceUrl)
        && TryGetCanonicalResourceUrl(resourceUrl, out var resourceCanonicalUrl, out _)
        && string.Equals(canonicalUrl, resourceCanonicalUrl, StringComparison.Ordinal);

    private static PluginVersionInfo? ToPluginVersionInfo(CodeflingResource resource)
    {
        var version = resource.Version?.Trim();
        if (string.IsNullOrWhiteSpace(version))
        {
            return null;
        }

        return new PluginVersionInfo(version, ParseLastUpdatedDate(resource.Updated));
    }

    private static DateOnly? ParseLastUpdatedDate(long? unixSeconds) =>
        unixSeconds is long seconds
        && seconds > 0
        && seconds <= DateTimeOffset.MaxValue.ToUnixTimeSeconds()
            ? DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime)
            : null;

    private bool TryGetCanonicalResourceUrl(
        Uri sourceUrl,
        out string canonicalUrl,
        out string categoryId)
    {
        canonicalUrl = string.Empty;
        categoryId = string.Empty;

        if (!IsSupportedSourceHost(sourceUrl)
            || !TryReadResourcePath(sourceUrl, out var kind, out var slug)
            || !_options.Categories.TryGetValue(kind, out var resolvedCategory))
        {
            return false;
        }

        categoryId = resolvedCategory;
        canonicalUrl = $"{_canonicalHost}/{kind}/{slug}";
        return true;
    }

    private bool IsSupportedSourceHost(Uri sourceUrl) =>
        sourceUrl.IsAbsoluteUri
        && (sourceUrl.Scheme == Uri.UriSchemeHttp || sourceUrl.Scheme == Uri.UriSchemeHttps)
        && (string.Equals(sourceUrl.Host, _canonicalHost, StringComparison.OrdinalIgnoreCase)
            || string.Equals(sourceUrl.Host, "www." + _canonicalHost, StringComparison.OrdinalIgnoreCase));

    private static bool TryReadResourcePath(Uri sourceUrl, out string kind, out string slug)
    {
        kind = string.Empty;
        slug = string.Empty;

        var path = sourceUrl.GetComponents(UriComponents.Path, UriFormat.Unescaped).Trim('/');
        var segments = path.Split('/', StringSplitOptions.None);
        if (segments.Length != 2 || string.IsNullOrWhiteSpace(segments[1]))
        {
            return false;
        }

        kind = segments[0];
        slug = segments[1];
        return true;
    }

    private sealed record CodeflingResource(
        string? Title,
        string? Url,
        string? Version,
        long? Updated);
}
