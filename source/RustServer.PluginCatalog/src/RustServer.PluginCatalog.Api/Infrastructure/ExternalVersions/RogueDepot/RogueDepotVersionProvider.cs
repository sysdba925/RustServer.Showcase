using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;
using System.Globalization;

namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.RogueDepot;

public sealed class RogueDepotVersionProvider : IVersionProvider
{
    private readonly RogueDepotListingClient _client;
    private readonly RogueDepotVersionOptions _options;
    private readonly Uri _baseUri;

    public RogueDepotVersionProvider(
        RogueDepotListingClient client,
        IOptions<RogueDepotVersionOptions> options)
    {
        _client = client;
        _options = options.Value;
        _baseUri = new Uri(_options.BaseUrl);
    }

    public bool CanHandle(Uri sourceUrl) => TryGetListing(sourceUrl, out _, out _);

    public async Task<PluginVersionInfo?> GetLatestAsync(
        string pluginName,
        string sourceUrl,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!Uri.TryCreate(sourceUrl, UriKind.Absolute, out var uri)
            || !TryGetListing(uri, out var creator, out var slug))
        {
            return null;
        }

        // The public API accepts a name, not the slug or listing URL.
        var lookupName = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(
            slug.Replace('-', ' ').Replace('_', ' '));
        return await _client.GetLatestAsync(lookupName, creator, slug, cancellationToken);
    }

    private bool TryGetListing(Uri sourceUrl, out string creator, out string slug)
    {
        creator = string.Empty;
        slug = string.Empty;
        if (!IsSupportedHost(sourceUrl) || sourceUrl.Query.Length > 0 || sourceUrl.Fragment.Length > 0)
        {
            return false;
        }

        var prefix = _options.ListingPathPrefix.Trim('/');
        var path = sourceUrl.GetComponents(UriComponents.Path, UriFormat.Unescaped).Trim('/');
        if (!path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parts = path[(prefix.Length + 1)..].Split('/');
        if (parts.Length != 2 || !IsValidPart(parts[0]) || !IsValidPart(parts[1]))
        {
            return false;
        }

        creator = parts[0];
        slug = parts[1];
        return true;
    }

    private bool IsSupportedHost(Uri sourceUrl) =>
        sourceUrl.IsAbsoluteUri
        && (sourceUrl.Scheme == Uri.UriSchemeHttp || sourceUrl.Scheme == Uri.UriSchemeHttps)
        && sourceUrl.UserInfo.Length == 0
        && sourceUrl.IsDefaultPort
        && (string.Equals(sourceUrl.Host, _baseUri.Host, StringComparison.OrdinalIgnoreCase)
            || string.Equals(sourceUrl.Host, "www." + _baseUri.Host, StringComparison.OrdinalIgnoreCase));

    private static bool IsValidPart(string value) =>
        value.Length is >= 1 and <= 160
        && value.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '-' or '_');
}
