using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions;
using System.Net.Http.Headers;
using System.Text.Json;

namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.LoneDesign;

public sealed class LoneDesignVersionProvider : IVersionProvider
{
    private const int MaxApiBytes = 8 * 1024 * 1024;
    private const string HttpClientName = "LoneDesignVersionFeed";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<LoneDesignVersionProvider> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly LoneDesignVersionOptions _options;
    private readonly Uri _baseUri;
    private readonly Uri _apiUri;
    private readonly SemaphoreSlim _cacheLock = new(1, 1);

    private LoneDesignPluginVersionEntry?[]? _cachedEntries;
    private DateTimeOffset _cacheExpiresAt;

    public LoneDesignVersionProvider(
        IHttpClientFactory httpClientFactory,
        IOptions<LoneDesignVersionOptions> options,
        ILogger<LoneDesignVersionProvider> logger,
        TimeProvider timeProvider)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _timeProvider = timeProvider;
        _options = options.Value;
        _baseUri = new Uri(_options.BaseUrl);
        _apiUri = new Uri(new Uri(_options.ApiBaseUrl), _options.PluginsPath);
    }

    public bool CanHandle(Uri sourceUrl) => TryGetProductPath(sourceUrl, out _);

    public async Task<PluginVersionInfo?> GetLatestAsync(
        string pluginName,
        string sourceUrl,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!Uri.TryCreate(sourceUrl, UriKind.Absolute, out var sourceUri)
            || !TryGetProductPath(sourceUri, out var requestedPath))
        {
            return null;
        }

        try
        {
            var entries = await GetFeedAsync(cancellationToken);

            var matches = entries.Where(item =>
                item?.Url is not null
                && Uri.TryCreate(item.Url, UriKind.Absolute, out var entryUri)
                && TryGetProductPath(entryUri, out var entryPath)
                && entryPath.Equals(requestedPath, StringComparison.OrdinalIgnoreCase)).ToArray();

            if (matches.Length == 0)
            {
                throw new VersionProviderOperationException(CatalogFailures.LoneDesignPluginNotFound(
                    ExternalVersionResponseDiagnostics.DescribeRequest(
                        "Lone.Design", _apiUri,
                        $"No product with URL '{sourceUri.AbsoluteUri}' was found in the version feed.")));
            }

            if (matches.Length != 1 || string.IsNullOrWhiteSpace(matches[0]!.Version))
            {
                throw new VersionProviderOperationException(CatalogFailures.LoneDesignUnavailable(
                    ExternalVersionResponseDiagnostics.DescribeRequest(
                        "Lone.Design", _apiUri,
                        $"Duplicate product URLs or missing version for '{sourceUri.AbsoluteUri}'.")));
            }

            // date_modified is the WooCommerce product-edit timestamp, not a release date.
            return new PluginVersionInfo(matches[0]!.Version!.Trim(), null);
        }
        catch (HttpRequestException exception)
        {
            throw Unavailable("Request failed", exception);
        }
        catch (IOException exception)
        {
            throw Unavailable("Response could not be read", exception);
        }
        catch (JsonException exception)
        {
            throw Unavailable("Invalid JSON response", exception);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw Unavailable("Request timed out", exception);
        }
    }

    private async Task<LoneDesignPluginVersionEntry?[]> GetFeedAsync(CancellationToken cancellationToken)
    {
        await _cacheLock.WaitAsync(cancellationToken);
        try
        {
            if (_cachedEntries is not null && _timeProvider.GetUtcNow() < _cacheExpiresAt)
            {
                return _cachedEntries;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));

            var entries = await DownloadFeedAsync(timeout.Token);
            _cachedEntries = entries;
            _cacheExpiresAt = _timeProvider.GetUtcNow().AddDays(1);
            return entries;
        }
        finally
        {
            _cacheLock.Release();
        }
    }

    private async Task<LoneDesignPluginVersionEntry?[]> DownloadFeedAsync(CancellationToken cancellationToken)
    {
        using var client = _httpClientFactory.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Get, _apiUri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.ParseAdd("RustServer.PluginCatalog/1.0");

        using var response = await client.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var detail = await ExternalVersionResponseDiagnostics.DescribeAsync(
                "Lone.Design", _apiUri, response, "Version feed request failed.", cancellationToken);
            _logger.LogWarning("{UpstreamDetail}", detail);
            throw new VersionProviderOperationException(CatalogFailures.LoneDesignUnavailable(detail));
        }

        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is not null
            && !mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
            && !mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase))
        {
            var detail = await ExternalVersionResponseDiagnostics.DescribeAsync(
                "Lone.Design", _apiUri, response, "Expected a JSON plugin list.", cancellationToken);
            throw new VersionProviderOperationException(CatalogFailures.LoneDesignUnavailable(detail));
        }

        var json = await ReadBoundedJsonAsync(response, cancellationToken);
        return JsonSerializer.Deserialize<LoneDesignPluginVersionEntry?[]>(json, JsonOptions)
            ?? throw new JsonException("Version feed must be a JSON array.");
    }

    private async Task<string> ReadBoundedJsonAsync(
        HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > MaxApiBytes)
        {
            throw TooLarge();
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];

        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken);
            if (read == 0)
            {
                break;
            }

            if (buffer.Length + read > MaxApiBytes)
            {
                throw TooLarge();
            }

            buffer.Write(chunk, 0, read);
        }

        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    private VersionProviderOperationException TooLarge() =>
        new(CatalogFailures.LoneDesignUnavailable(
            ExternalVersionResponseDiagnostics.DescribeRequest(
                "Lone.Design", _apiUri, "Version feed exceeded the 8 MiB response size limit.")));

    private bool TryGetProductPath(Uri sourceUrl, out string path)
    {
        path = string.Empty;
        if (!sourceUrl.IsAbsoluteUri
            || sourceUrl.Scheme is not ("http" or "https")
            || !(sourceUrl.Host.Equals(_baseUri.Host, StringComparison.OrdinalIgnoreCase)
                 || sourceUrl.Host.Equals("www." + _baseUri.Host, StringComparison.OrdinalIgnoreCase))
            || !(sourceUrl.IsDefaultPort || sourceUrl.Port == _baseUri.Port))
        {
            return false;
        }

        var rawPath = sourceUrl.GetComponents(UriComponents.Path, UriFormat.Unescaped).Trim('/');
        var segments = rawPath.Split('/', StringSplitOptions.None);

        if (segments.Length != 2
            || !segments[0].Equals("product", StringComparison.OrdinalIgnoreCase)
            || segments[1].Length is < 1 or > 160
            || !segments[1].All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_'))
        {
            return false;
        }

        path = segments[1];
        return true;
    }

    private VersionProviderOperationException Unavailable(string message, Exception exception)
    {
        var detail = ExternalVersionResponseDiagnostics.DescribeRequest(
            "Lone.Design", _apiUri, $"{message}: {exception.Message}");
        _logger.LogWarning(exception, "{Detail}", detail);
        return new VersionProviderOperationException(
            CatalogFailures.LoneDesignUnavailable(detail), exception);
    }
}
