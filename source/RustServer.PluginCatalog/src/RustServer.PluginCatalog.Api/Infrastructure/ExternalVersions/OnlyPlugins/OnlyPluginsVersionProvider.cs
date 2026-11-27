using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;
using RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.OnlyPlugins;

public sealed class OnlyPluginsVersionProvider : IVersionProvider
{
    private const int MaxResponseBytes = 4 * 1024 * 1024;

    private readonly HttpClient _httpClient;
    private readonly ILogger<OnlyPluginsVersionProvider> _logger;
    private readonly OnlyPluginsVersionOptions _options;
    private readonly Uri _baseUri;

    public OnlyPluginsVersionProvider(
        HttpClient httpClient,
        IOptions<OnlyPluginsVersionOptions> options,
        ILogger<OnlyPluginsVersionProvider> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
        _baseUri = new Uri(_options.BaseUrl);
    }

    public bool CanHandle(Uri sourceUrl) => TryGetProductId(sourceUrl, out _);

    public async Task<PluginVersionInfo?> GetLatestAsync(
        string pluginName,
        string sourceUrl,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Uri.TryCreate(sourceUrl, UriKind.Absolute, out var sourceUri)
            || !TryGetProductId(sourceUri, out var productId))
        {
            return null;
        }

        var requestUri = new Uri(_baseUri, "?action=api_plugin&id=" + productId.ToString("D"));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));

        try
        {
            return await RequestLatestAsync(requestUri, productId, timeout.Token);
        }
        catch (HttpRequestException exception)
        {
            throw Unavailable(requestUri, "Request failed", exception);
        }
        catch (IOException exception)
        {
            throw Unavailable(requestUri, "Response could not be read", exception);
        }
        catch (JsonException exception)
        {
            throw Unavailable(requestUri, "Invalid JSON response", exception);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw Unavailable(requestUri, "Request timed out", exception);
        }
    }

    private async Task<PluginVersionInfo> RequestLatestAsync(
        Uri requestUri,
        Guid requestedId,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.ParseAdd("RustServer.PluginCatalog/1.0");

        using var response = await _httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var detail = await ExternalVersionResponseDiagnostics.DescribeAsync(
                "OnlyPlugins", requestUri, response, "Upstream HTTP failure.", cancellationToken);
            _logger.LogWarning("{UpstreamDetail}", detail);
            throw new VersionProviderOperationException(
                response.StatusCode == HttpStatusCode.NotFound
                    ? CatalogFailures.OnlyPluginsPluginNotFound(detail)
                    : CatalogFailures.OnlyPluginsUnavailable(detail));
        }

        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is not null
            && !mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
            && !mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase))
        {
            var detail = await ExternalVersionResponseDiagnostics.DescribeAsync(
                "OnlyPlugins", requestUri, response, "Expected JSON plugin details.", cancellationToken);
            throw new VersionProviderOperationException(CatalogFailures.OnlyPluginsUnavailable(detail));
        }

        var json = await ReadBoundedJsonAsync(response, requestUri, cancellationToken);
        return ParseVersion(json, requestedId, requestUri);
    }

    private async Task<string> ReadBoundedJsonAsync(
        HttpResponseMessage response,
        Uri requestUri,
        CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > MaxResponseBytes)
        {
            throw TooLarge(requestUri, response);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var content = new MemoryStream();
        var buffer = new byte[8192];

        while (true)
        {
            var count = await stream.ReadAsync(buffer, cancellationToken);
            if (count == 0)
            {
                return Encoding.UTF8.GetString(content.ToArray());
            }

            if (content.Length + count > MaxResponseBytes)
            {
                throw TooLarge(requestUri, response);
            }

            content.Write(buffer, 0, count);
        }
    }

    private static PluginVersionInfo ParseVersion(string json, Guid requestedId, Uri requestUri)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("OnlyPlugins response must be an object.");
        }

        var status = ReadString(root, "status");
        if (status == "not_found")
        {
            throw new VersionProviderOperationException(CatalogFailures.OnlyPluginsPluginNotFound(
                ExternalVersionResponseDiagnostics.DescribeRequest(
                    "OnlyPlugins", requestUri, $"Product '{requestedId:D}' was not found.")));
        }

        if (status != "ok")
        {
            throw new VersionProviderOperationException(CatalogFailures.OnlyPluginsUnavailable(
                ExternalVersionResponseDiagnostics.DescribeRequest(
                    "OnlyPlugins", requestUri, $"Unexpected API status '{status ?? "missing"}'.")));
        }

        if (!root.TryGetProperty("count", out var countElement)
            || countElement.ValueKind != JsonValueKind.Number
            || !countElement.TryGetInt32(out var count)
            || count != 1
            || !root.TryGetProperty("plugins", out var plugins)
            || plugins.ValueKind != JsonValueKind.Array
            || plugins.GetArrayLength() != 1)
        {
            throw new JsonException("OnlyPlugins response does not contain exactly one plugin.");
        }

        var plugin = plugins[0];
        if (plugin.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("OnlyPlugins plugin must be an object.");
        }

        var id = ReadString(plugin, "id");
        if (!Guid.TryParseExact(id, "D", out var returnedId))
        {
            throw new JsonException("OnlyPlugins plugin has an invalid id.");
        }

        if (returnedId != requestedId)
        {
            throw new VersionProviderOperationException(CatalogFailures.OnlyPluginsPluginNotFound(
                ExternalVersionResponseDiagnostics.DescribeRequest(
                    "OnlyPlugins", requestUri, $"Returned plugin ID '{returnedId:D}' did not match '{requestedId:D}'.")));
        }

        var version = ReadString(plugin, "version")?.Trim();
        if (string.IsNullOrWhiteSpace(version))
        {
            throw new JsonException("OnlyPlugins plugin has no usable version.");
        }

        // updated_at describes a listing update, not a verified software release date.
        return new PluginVersionInfo(version, null);
    }

    private bool TryGetProductId(Uri sourceUrl, out Guid productId)
    {
        productId = default;
        if (!sourceUrl.IsAbsoluteUri
            || sourceUrl.Scheme is not ("https" or "http")
            || sourceUrl.UserInfo.Length > 0
            || !sourceUrl.IsDefaultPort
            || sourceUrl.AbsolutePath != "/"
            || sourceUrl.Fragment.Length > 0
            || !(sourceUrl.Host.Equals(_baseUri.Host, StringComparison.OrdinalIgnoreCase)
                 || sourceUrl.Host.Equals("www." + _baseUri.Host, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var query = QueryHelpers.ParseQuery(sourceUrl.Query);
        return query.TryGetValue("page", out var page)
            && page.Count == 1
            && string.Equals(page[0], "view", StringComparison.OrdinalIgnoreCase)
            && query.TryGetValue("id", out var id)
            && id.Count == 1
            && Guid.TryParseExact(id[0], "D", out productId)
            && productId != Guid.Empty;
    }

    private static string? ReadString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static VersionProviderOperationException TooLarge(Uri requestUri, HttpResponseMessage response) =>
        new(CatalogFailures.OnlyPluginsUnavailable(ExternalVersionResponseDiagnostics.Describe(
            "OnlyPlugins", requestUri, response, "Plugin details exceeded the 4 MiB response limit.")));

    private VersionProviderOperationException Unavailable(
        Uri requestUri, string message, Exception exception)
    {
        var detail = ExternalVersionResponseDiagnostics.DescribeRequest(
            "OnlyPlugins", requestUri, $"{message}: {exception.Message}");
        _logger.LogWarning(exception, "{Detail}", detail);
        return new VersionProviderOperationException(CatalogFailures.OnlyPluginsUnavailable(detail), exception);
    }
}
