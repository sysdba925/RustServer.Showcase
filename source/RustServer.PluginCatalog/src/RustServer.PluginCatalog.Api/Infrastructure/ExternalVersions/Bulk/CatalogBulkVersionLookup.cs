using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

namespace RustServer.PluginCatalog.Api.Infrastructure.ExternalVersions.Bulk;

/// <summary>
/// Reads public, fixed-host JSON catalogs. Never downloads executable plugin files.
/// Exact upstream identity is mandatory: a similarly named product is not a match.
/// </summary>
public sealed class CatalogBulkVersionLookup(HttpClient client) : IBulkVersionLookup
{
    private const int MaxResponseBytes = 24 * 1024 * 1024;
    private readonly HttpClient _client = client;

    public Task<IReadOnlyDictionary<Guid, PluginVersionInfo>> LookupAsync(
        string siteKey, IReadOnlyList<BulkVersionRequest> plugins, CancellationToken cancellationToken) =>
        siteKey switch
        {
            "codefling.com" => CodeflingAsync(plugins, cancellationToken),
            "rusthq.com" => RustHqAsync(plugins, cancellationToken),
            "onlyplugins.lol" => OnlyPluginsAsync(plugins, cancellationToken),
            "umod.org" => UmodAsync(plugins, cancellationToken),
            _ => throw new ArgumentException("Bulk API is not supported for this site.", nameof(siteKey))
        };

    private async Task<IReadOnlyDictionary<Guid, PluginVersionInfo>> CodeflingAsync(
        IReadOnlyList<BulkVersionRequest> plugins, CancellationToken ct)
    {
        var results = new Dictionary<Guid, PluginVersionInfo>();
        foreach (var (categoryPath, categoryId) in new[] { ("plugins", 2), ("extensions", 19) })
        {
            var matching = plugins.Where(plugin =>
                new Uri(plugin.SourceUrl).AbsolutePath.StartsWith("/" + categoryPath + "/", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matching.Length == 0) continue;

            using var json = await GetJsonAsync("https://codefling.com/db/?category=" + categoryId, ct);
            if (json.RootElement.ValueKind != JsonValueKind.Array)
                throw new JsonException("Codefling bulk response must be an array.");

            var byUrl = new Dictionary<string, (string Name, PluginVersionInfo Version)>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in json.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var url = ReadString(item, "url");
                var title = ReadString(item, "title");
                var version = ReadString(item, "version");
                if (url is null || title is null || string.IsNullOrWhiteSpace(version)
                    || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) continue;
                byUrl[Canonical(uri)] = (title, new PluginVersionInfo(version.Trim(),
                    ReadUnixDate(item, "updated")));
            }

            foreach (var plugin in matching)
            {
                if (byUrl.TryGetValue(Canonical(new Uri(plugin.SourceUrl)), out var item)
                    && string.Equals(item.Name, plugin.Name, StringComparison.Ordinal))
                    results[plugin.PluginId] = item.Version;
            }
        }

        return results;
    }

    private async Task<IReadOnlyDictionary<Guid, PluginVersionInfo>> RustHqAsync(
        IReadOnlyList<BulkVersionRequest> plugins, CancellationToken ct)
    {
        var results = new Dictionary<Guid, PluginVersionInfo>();
        await ReadRustHqAsync("https://data.rusthq.com/v1/products.plugins.json", plugins, results, ct);
        // The same existing single provider accepts RustHQ applications as well as plugins.
        if (results.Count < plugins.Count)
            await ReadRustHqAsync("https://data.rusthq.com/v1/products.applications.json",
                plugins.Where(plugin => !results.ContainsKey(plugin.PluginId)).ToArray(), results, ct);
        return results;
    }

    private async Task ReadRustHqAsync(string url, IReadOnlyList<BulkVersionRequest> plugins,
        IDictionary<Guid, PluginVersionInfo> results, CancellationToken ct)
    {
        using var json = await GetJsonAsync(url, ct);
        var root = json.RootElement;
        if (!root.TryGetProperty("products", out var products) || products.ValueKind != JsonValueKind.Array
            || !root.TryGetProperty("truncated", out var truncated)
            || truncated.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || truncated.GetBoolean()
            || !root.TryGetProperty("count", out var count) || count.ValueKind != JsonValueKind.Number || !count.TryGetInt32(out var expected)
            || expected != products.GetArrayLength())
            throw new JsonException("RustHQ bulk product feed is incomplete.");

        var byUrl = new Dictionary<string, PluginVersionInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in products.EnumerateArray())
        {
            var sourceUrl = ReadString(item, "url");
            var version = ReadString(item, "version");
            if (sourceUrl is null || string.IsNullOrWhiteSpace(version)
                || !Uri.TryCreate(sourceUrl, UriKind.Absolute, out var uri)) continue;
            byUrl[Canonical(uri)] = new PluginVersionInfo(version.Trim(), ReadDate(item, "updated_at"));
        }

        foreach (var plugin in plugins)
        {
            if (byUrl.TryGetValue(Canonical(new Uri(plugin.SourceUrl)), out var value))
                results[plugin.PluginId] = value;
        }
    }

    private async Task<IReadOnlyDictionary<Guid, PluginVersionInfo>> OnlyPluginsAsync(
        IReadOnlyList<BulkVersionRequest> plugins, CancellationToken ct)
    {
        var results = new Dictionary<Guid, PluginVersionInfo>();
        var requested = plugins.Select(plugin => (plugin, Id: GetOnlyPluginsId(plugin.SourceUrl)))
            .Where(item => item.Id.HasValue)
            .GroupBy(item => item.Id!.Value)
            .ToDictionary(group => group.Key, group => group.Select(item => item.plugin).ToArray());

        for (var page = 1; page <= 100; page++)
        {
            using var json = await GetJsonAsync(
                "https://onlyplugins.lol/?action=api_plugins&page=" + page + "&per_page=100", ct);
            var root = json.RootElement;
            if (ReadString(root, "status") != "ok"
                || !root.TryGetProperty("plugins", out var products) || products.ValueKind != JsonValueKind.Array
                || !root.TryGetProperty("total_pages", out var pages)
                || pages.ValueKind != JsonValueKind.Number || !pages.TryGetInt32(out var totalPages) || totalPages < 1 || totalPages > 100)
                throw new JsonException("OnlyPlugins bulk response is incomplete.");

            foreach (var item in products.EnumerateArray())
            {
                var id = ReadString(item, "id");
                var version = ReadString(item, "version");
                if (Guid.TryParse(id, out var pluginId) && requested.TryGetValue(pluginId, out var candidates)
                    && !string.IsNullOrWhiteSpace(version))
                    foreach (var candidate in candidates)
                        results[candidate.PluginId] = new PluginVersionInfo(version.Trim(), null);
            }

            if (page >= totalPages || results.Count == requested.Values.Sum(group => group.Length)) break;
        }

        return results;
    }

    private async Task<IReadOnlyDictionary<Guid, PluginVersionInfo>> UmodAsync(
        IReadOnlyList<BulkVersionRequest> plugins, CancellationToken ct)
    {
        var results = new Dictionary<Guid, PluginVersionInfo>();
        var bySlug = plugins.Where(plugin => new Uri(plugin.SourceUrl).AbsolutePath.StartsWith("/plugins/"))
            .GroupBy(plugin => new Uri(plugin.SourceUrl).AbsolutePath.TrimEnd('/').Split('/').Last(),
                StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.OrdinalIgnoreCase);

        for (var page = 1; page <= 250 && results.Count < bySlug.Values.Sum(group => group.Length); page++)
        {
            if (page > 1)
                await Task.Delay(500, ct); // Keep paginated upstream requests paced.
            var url = "https://umod.org/plugins/search.json?query=&page=" + page
                + "&sort=latest_release_at&sortdir=desc&filter=&categories%5B%5D=rust&author=";
            using var json = await GetJsonAsync(url, ct);
            var root = json.RootElement;
            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array
                || !root.TryGetProperty("last_page", out var last) || last.ValueKind != JsonValueKind.Number || !last.TryGetInt32(out var lastPage)
                || lastPage is < 1 or > 250)
                throw new JsonException("uMod bulk search response is incomplete.");

            foreach (var item in data.EnumerateArray())
            {
                var slug = ReadString(item, "slug");
                var version = ReadString(item, "latest_release_version");
                if (slug is null || string.IsNullOrWhiteSpace(version)
                    || !bySlug.TryGetValue(slug, out var matched)) continue;
                foreach (var plugin in matched)
                {
                    // Require the exact canonical URL as well as the slug.
                    var returnedUrl = ReadString(item, "url");
                    if (returnedUrl is not null
                        && Uri.TryCreate(returnedUrl, UriKind.Absolute, out var uri)
                        && Canonical(uri) == Canonical(new Uri(plugin.SourceUrl)))
                        results[plugin.PluginId] = new PluginVersionInfo(version.Trim(),
                            ReadDate(item, "latest_release_at_atom"));
                }
            }

            if (page >= lastPage || results.Count == plugins.Count) break;
        }

        return results;
    }

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.ParseAdd("RustServer.PluginCatalog/1.0");
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(MaxResponseBytes, ct);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }

    private static string Canonical(Uri uri) =>
        uri.Host.Replace("www.", "", StringComparison.OrdinalIgnoreCase).ToLowerInvariant()
        + uri.AbsolutePath.TrimEnd('/').ToLowerInvariant()
        + (uri.Host.Contains("onlyplugins.lol", StringComparison.OrdinalIgnoreCase)
            ? uri.Query.ToLowerInvariant() : "");

    private static Guid? GetOnlyPluginsId(string url)
    {
        var query = QueryHelpers.ParseQuery(new Uri(url).Query);
        return query.TryGetValue("id", out var value) && Guid.TryParse(value.ToString(), out var id)
            ? id : null;
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;

    private static DateOnly? ReadDate(JsonElement element, string name)
    {
        var raw = ReadString(element, name);
        return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var value)
            ? DateOnly.FromDateTime(value.UtcDateTime) : null;
    }

    private static DateOnly? ReadUnixDate(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var property)
            || property.ValueKind != JsonValueKind.Number
            || !property.TryGetInt64(out var seconds)) return null;
        try { return DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime); }
        catch (ArgumentOutOfRangeException) { return null; }
    }
}
