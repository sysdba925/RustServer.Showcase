using Microsoft.Extensions.Logging;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;
using System.Net;
using System.Net.Http.Headers;
using System.Globalization;
using System.Text.Json;
using System.Text;

namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.RustHq;

public sealed class RustHqProductClient
{
    private const int MaxProductBytes = 4 * 1024 * 1024;

    private readonly HttpClient _httpClient;
    private readonly ILogger<RustHqProductClient> _logger;
    private readonly RustHqVersionOptions _options;
    private readonly Uri _manifestBaseUri;

    public RustHqProductClient(
        HttpClient httpClient,
        IOptions<RustHqVersionOptions> options,
        ILogger<RustHqProductClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
        _manifestBaseUri = new Uri(_options.ManifestBaseUrl);
    }

    public async Task<PluginVersionInfo> GetLatestAsync(
        string slug,
        string canonicalUrl,
        CancellationToken cancellationToken)
    {
        var path = _options.ProductManifestPathTemplate.Replace("{slug}", slug, StringComparison.Ordinal);
        var requestUri = new Uri(_manifestBaseUri, path);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));

        try
        {
            var json = await RequestProductAsync(requestUri, timeout.Token);
            return ReadVersionInfo(json, slug, canonicalUrl);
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
            throw WrapUnavailable("Invalid product metadata", exception, requestUri);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw WrapUnavailable("Request timed out", exception, requestUri);
        }
    }

    private async Task<string> RequestProductAsync(Uri requestUri, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.ParseAdd("RustServer.PluginCatalog/1.0");

        using var response = await _httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var detail = await ExternalVersionResponseDiagnostics.DescribeAsync(
                "RustHQ", requestUri, response, "Upstream HTTP failure.", cancellationToken);
            _logger.LogWarning("{UpstreamDetail}", detail);
            throw new VersionProviderOperationException(
                response.StatusCode == HttpStatusCode.NotFound
                    ? CatalogFailures.RustHqPluginNotFound(detail)
                    : CatalogFailures.RustHqUnavailable(detail));
        }

        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is not null
            && mediaType != "application/json"
            && !mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase))
        {
            throw new VersionProviderOperationException(
                CatalogFailures.RustHqUnavailable(
                    await ExternalVersionResponseDiagnostics.DescribeAsync(
                        "RustHQ", requestUri, response, "Expected JSON product metadata.", cancellationToken)));
        }

        return await ReadBoundedProductAsync(response, requestUri, cancellationToken);
    }

    private static async Task<string> ReadBoundedProductAsync(
        HttpResponseMessage response, Uri requestUri, CancellationToken cancellationToken)
    {
        var content = response.Content;
        if (content.Headers.ContentLength > MaxProductBytes)
        {
            throw new VersionProviderOperationException(
                CatalogFailures.RustHqUnavailable(ExternalVersionResponseDiagnostics.Describe(
                    "RustHQ", requestUri, response, "Product response exceeded the size limit.")));
        }

        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var result = new MemoryStream();
        var buffer = new byte[8192];

        while (true)
        {
            var count = await stream.ReadAsync(buffer, cancellationToken);
            if (count == 0)
            {
                return Encoding.UTF8.GetString(result.ToArray());
            }

            if (result.Length + count > MaxProductBytes)
            {
                throw new VersionProviderOperationException(
                    CatalogFailures.RustHqUnavailable(ExternalVersionResponseDiagnostics.Describe(
                    "RustHQ", requestUri, response, "Product response exceeded the size limit.")));
            }

            result.Write(buffer, 0, count);
        }
    }

    private static PluginVersionInfo ReadVersionInfo(string json, string slug, string canonicalUrl)
    {
        using var document = JsonDocument.Parse(json);
        var product = document.RootElement;

        if (product.ValueKind != JsonValueKind.Object
            || !string.Equals(ReadString(product, "slug"), slug, StringComparison.Ordinal)
            || !string.Equals(ReadString(product, "url"), canonicalUrl, StringComparison.Ordinal))
        {
            throw new JsonException("RustHQ product identity does not match the source URL.");
        }

        var version = ReadString(product, "version")?.Trim();
        if (string.IsNullOrWhiteSpace(version))
        {
            throw new JsonException("RustHQ product has no usable version.");
        }

        var publishedAt = ReadString(product, "updated_at");
        DateOnly? publishedDate = null;
        if (DateTimeOffset.TryParse(
            publishedAt,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var updatedAt))
        {
            publishedDate = DateOnly.FromDateTime(updatedAt.UtcDateTime);
        }

        return new PluginVersionInfo(version, publishedDate);
    }

    private static string? ReadString(JsonElement product, string field) =>
        product.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private VersionProviderOperationException WrapUnavailable(
        string message, Exception exception, Uri requestUri)
    {
        var detail = ExternalVersionResponseDiagnostics.DescribeRequest(
            "RustHQ", requestUri, $"{message}: {exception.Message}");
        _logger.LogWarning(exception, "{Detail}", detail);
        return new VersionProviderOperationException(
            CatalogFailures.RustHqUnavailable(detail), exception);
    }
}
