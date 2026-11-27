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

namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.RogueDepot;

public sealed class RogueDepotListingClient
{
    private const int MaxListingBytes = 4 * 1024 * 1024;

    private readonly HttpClient _httpClient;
    private readonly ILogger<RogueDepotListingClient> _logger;
    private readonly RogueDepotVersionOptions _options;
    private readonly Uri _baseUri;

    public RogueDepotListingClient(
        HttpClient httpClient,
        IOptions<RogueDepotVersionOptions> options,
        ILogger<RogueDepotListingClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
        _baseUri = new Uri(_options.BaseUrl);
    }

    public async Task<PluginVersionInfo> GetLatestAsync(
        string name,
        string creator,
        string slug,
        CancellationToken cancellationToken)
    {
        var lookupUri = new Uri(
            _baseUri,
            _options.LookupPath.TrimStart('/') + "?name=" + Uri.EscapeDataString(name));
        var lookupDescription = "RogueDepot GET " + lookupUri.AbsoluteUri;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));

        try
        {
            var json = await RequestListingAsync(lookupUri, timeout.Token);
            return ReadVersionInfo(json, creator, slug) ?? throw new VersionProviderOperationException(
                CatalogFailures.RogueDepotPluginNotFound(
                    lookupDescription + " returned a listing that did not match the source creator and slug."));
        }
        catch (HttpRequestException exception)
        {
            throw WrapUnavailable(lookupDescription + " failed", exception);
        }
        catch (IOException exception)
        {
            throw WrapUnavailable(lookupDescription + " response could not be read", exception);
        }
        catch (JsonException exception)
        {
            throw WrapUnavailable(lookupDescription + " returned invalid listing metadata", exception);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw WrapUnavailable(lookupDescription + " timed out", exception);
        }
    }

    private async Task<string> RequestListingAsync(Uri lookupUri, CancellationToken cancellationToken)
    {

        using var request = new HttpRequestMessage(HttpMethod.Get, lookupUri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.ParseAdd("RustServer.PluginCatalog/1.0");

        using var response = await _httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var detail = await ExternalVersionResponseDiagnostics.DescribeAsync(
                "RogueDepot", lookupUri, response, "Upstream HTTP failure.", cancellationToken);
            _logger.LogWarning("{UpstreamDetail}", detail);
            throw new VersionProviderOperationException(
                response.StatusCode == HttpStatusCode.NotFound
                    ? CatalogFailures.RogueDepotPluginNotFound(detail)
                    : CatalogFailures.RogueDepotUnavailable(detail));
        }

        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is not null
            && mediaType != "application/json"
            && !mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase))
        {
            throw new VersionProviderOperationException(
                CatalogFailures.RogueDepotUnavailable(
                    await ExternalVersionResponseDiagnostics.DescribeAsync(
                        "RogueDepot", lookupUri, response, "Expected JSON listing.", cancellationToken)));
        }

        return await ReadBoundedListingAsync(response, lookupUri, cancellationToken);
    }

    private static async Task<string> ReadBoundedListingAsync(
        HttpResponseMessage response, Uri lookupUri, CancellationToken cancellationToken)
    {
        var content = response.Content;
        if (content.Headers.ContentLength > MaxListingBytes)
        {
            throw new VersionProviderOperationException(
                CatalogFailures.RogueDepotUnavailable(ExternalVersionResponseDiagnostics.Describe(
                    "RogueDepot", lookupUri, response, "Listing exceeded the response size limit.")));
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

            if (result.Length + count > MaxListingBytes)
            {
                throw new VersionProviderOperationException(
                    CatalogFailures.RogueDepotUnavailable(ExternalVersionResponseDiagnostics.Describe(
                    "RogueDepot", lookupUri, response, "Listing exceeded the response size limit.")));
            }

            result.Write(buffer, 0, count);
        }
    }

    private static PluginVersionInfo? ReadVersionInfo(
        string json, string expectedCreator, string expectedSlug)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("RogueDepot response must be an object.");
        }

        if (!root.TryGetProperty("plugin", out var plugin) || plugin.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (plugin.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("RogueDepot plugin has an invalid structure.");
        }

        if (!MatchesListing(plugin, expectedCreator, expectedSlug))
        {
            return null;
        }

        var version = ReadString(plugin, "currentVersion")?.Trim();
        if (string.IsNullOrWhiteSpace(version))
        {
            throw new JsonException("RogueDepot plugin has no currentVersion.");
        }

        return new PluginVersionInfo(version, FindPublishedDate(plugin, version));
    }

    private static bool MatchesListing(JsonElement plugin, string creator, string slug) =>
        string.Equals(ReadString(plugin, "slug"), slug, StringComparison.OrdinalIgnoreCase)
        && plugin.TryGetProperty("creator", out var author)
        && author.ValueKind == JsonValueKind.Object
        && string.Equals(ReadString(author, "username"), creator, StringComparison.OrdinalIgnoreCase);

    private static DateOnly? FindPublishedDate(JsonElement plugin, string version)
    {
        if (!plugin.TryGetProperty("versions", out var releases)
            || releases.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var release in releases.EnumerateArray())
        {
            if (release.ValueKind != JsonValueKind.Object
                || !string.Equals(ReadString(release, "version"), version, StringComparison.Ordinal))
            {
                continue;
            }

            var publishedAt = ReadString(release, "publishedAt");
            if (DateTimeOffset.TryParse(
                publishedAt,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var date))
            {
                return DateOnly.FromDateTime(date.UtcDateTime);
            }
        }

        return null;
    }

    private static string? ReadString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private VersionProviderOperationException WrapUnavailable(string message, Exception exception)
    {
        _logger.LogWarning(exception, "{Message}", message);
        return new VersionProviderOperationException(
            CatalogFailures.RogueDepotUnavailable(message + ": " + exception.Message),
            exception);
    }
}
