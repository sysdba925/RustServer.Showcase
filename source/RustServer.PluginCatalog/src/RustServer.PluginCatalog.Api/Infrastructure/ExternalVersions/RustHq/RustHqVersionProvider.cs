using Microsoft.Extensions.Options;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.RustHq;

public sealed class RustHqVersionProvider : IVersionProvider
{
    private readonly RustHqProductClient _client;
    private readonly RustHqVersionOptions _options;
    private readonly Uri _baseUri;

    public RustHqVersionProvider(
        RustHqProductClient client,
        IOptions<RustHqVersionOptions> options)
    {
        _client = client;
        _options = options.Value;
        _baseUri = new Uri(_options.BaseUrl);
    }

    public bool CanHandle(Uri sourceUrl) => TryGetSlug(sourceUrl, out _);

    public async Task<PluginVersionInfo?> GetLatestAsync(
        string pluginName,
        string sourceUrl,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!Uri.TryCreate(sourceUrl, UriKind.Absolute, out var sourceUri)
            || !TryGetSlug(sourceUri, out var slug))
        {
            return null;
        }

        return await _client.GetLatestAsync(slug, BuildProductUri(slug).AbsoluteUri, cancellationToken);
    }

    private Uri BuildProductUri(string slug) =>
        new(_baseUri, _options.ProductPathPrefix.Trim('/') + "/" + slug);

    private bool TryGetSlug(Uri sourceUrl, out string slug)
    {
        slug = string.Empty;
        if (!IsSupportedHost(sourceUrl) || sourceUrl.Query.Length > 0 || sourceUrl.Fragment.Length > 0)
        {
            return false;
        }

        var path = sourceUrl.GetComponents(UriComponents.Path, UriFormat.Unescaped).Trim('/');
        var prefix = _options.ProductPathPrefix.Trim('/');
        if (!path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var candidate = path[(prefix.Length + 1)..];
        if (candidate.Length is < 1 or > 160 || !candidate.All(IsSlugCharacter))
        {
            return false;
        }

        slug = candidate.ToLowerInvariant();
        return true;
    }

    private bool IsSupportedHost(Uri sourceUrl) =>
        sourceUrl.IsAbsoluteUri
        && (sourceUrl.Scheme == Uri.UriSchemeHttp || sourceUrl.Scheme == Uri.UriSchemeHttps)
        && sourceUrl.UserInfo.Length == 0
        && sourceUrl.IsDefaultPort
        && (string.Equals(sourceUrl.Host, _baseUri.Host, StringComparison.OrdinalIgnoreCase)
            || string.Equals(sourceUrl.Host, "www." + _baseUri.Host, StringComparison.OrdinalIgnoreCase));

    private static bool IsSlugCharacter(char character) =>
        character is >= 'a' and <= 'z'
        || character is >= 'A' and <= 'Z'
        || character is >= '0' and <= '9'
        || character is '-' or '_';
}
