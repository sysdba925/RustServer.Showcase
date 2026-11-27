using RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Bulk;

public sealed class RefreshCatalogPlanHandler(
    IPluginCatalogStore store,
    IVersionProviderFactory providerFactory)
{
    private readonly IPluginCatalogStore _store = store;
    private readonly IVersionProviderFactory _providerFactory = providerFactory;

    public async Task<CatalogRefreshPlan> HandleAsync(CancellationToken cancellationToken)
    {
        var candidates = new List<(string SiteKey, CatalogRefreshCandidate Candidate)>();
        const int pageSize = 100;
        for (var page = 1; ; page++)
        {
            var batch = await _store.ListPluginsAsync(
                new PluginListCriteria(page, pageSize, null, null), cancellationToken);

            foreach (var plugin in batch.Items)
            {
                // The existing single-refresh contract uses only the first source ordered by UUID.
                var source = plugin.Sources.OrderBy(item => item.Id).FirstOrDefault();
                var supported = source is not null
                    && Uri.TryCreate(source.Url, UriKind.Absolute, out var uri)
                    && _providerFactory.Create(uri) is not null;
                var siteKey = source is null ? "no-source" : GetSiteKey(source.Url);
                candidates.Add((siteKey, new CatalogRefreshCandidate(
                    plugin.Id, plugin.Name, plugin.CurrentKnownVersion, plugin.LastCheckedDate,
                    source?.Id, source?.Url, supported,
                    supported && IsBulkCandidate(siteKey, source!.Url))));
            }

            if (page * pageSize >= batch.TotalItems)
            {
                break;
            }
        }

        var sites = candidates
            .GroupBy(entry => entry.SiteKey, StringComparer.OrdinalIgnoreCase)
            .Select(group => new CatalogRefreshSite(
                group.Key,
                IsBulkSupported(group.Key) && group.Any(entry => entry.Candidate.BulkSupported),
                group.Select(entry => entry.Candidate).OrderBy(item => item.Name).ToArray()))
            .OrderBy(site => site.SiteKey)
            .ToArray();

        return new CatalogRefreshPlan(candidates.Count, sites);
    }

    public static string GetSiteKey(string sourceUrl)
    {
        if (!Uri.TryCreate(sourceUrl, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("https" or "http"))
        {
            return "invalid-source";
        }

        return uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
            ? uri.Host[4..].ToLowerInvariant()
            : uri.Host.ToLowerInvariant();
    }

    public static bool IsBulkCandidate(string siteKey, string sourceUrl) =>
        IsBulkSupported(siteKey)
        && (siteKey != "umod.org"
            || new Uri(sourceUrl).AbsolutePath.StartsWith("/plugins/", StringComparison.OrdinalIgnoreCase));

    public static bool IsBulkSupported(string siteKey) =>
        siteKey is "codefling.com" or "umod.org" or "rusthq.com" or "onlyplugins.lol";
}
