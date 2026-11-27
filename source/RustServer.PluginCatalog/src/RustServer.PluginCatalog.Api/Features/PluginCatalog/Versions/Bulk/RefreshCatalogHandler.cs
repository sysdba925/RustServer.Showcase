using RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Commands;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Bulk;

public sealed class RefreshCatalogHandler(
    RefreshCatalogPlanHandler planHandler,
    RefreshPluginVersionHandler individualHandler,
    IPluginCatalogStore store,
    IBulkVersionLookup bulkLookup)
{
    private static readonly SemaphoreSlim _refreshGate = new(1, 1);

    private readonly RefreshCatalogPlanHandler _planHandler = planHandler;
    private readonly RefreshPluginVersionHandler _individualHandler = individualHandler;
    private readonly IPluginCatalogStore _store = store;
    private readonly IBulkVersionLookup _bulkLookup = bulkLookup;

    public async Task<CatalogResult<CatalogRefreshReport>> HandleAsync(
        CatalogRefreshRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Sites is null
            || request.Sites.Count == 0
            || request.Sites.Any(setting => string.IsNullOrWhiteSpace(setting.SiteKey)
                || setting.IntervalMs is < 0 or > 60000
                || setting.Mode is not ("bulk" or "single" or "skip"))
            || request.Sites.Select(setting => setting.SiteKey)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count() != request.Sites.Count)
        {
            return CatalogResult<CatalogRefreshReport>.Fail(
                CatalogFailures.Validation("Provide one strategy per site: bulk, single or skip; intervalMs must be 0-60000."));
        }

        if (!await _refreshGate.WaitAsync(0, cancellationToken))
        {
            return CatalogResult<CatalogRefreshReport>.Fail(new CatalogFailure(
                CatalogFailureKind.Conflict, "catalog_refresh_in_progress",
                "Catalog refresh is already running.", "Wait for the current Catalog refresh to finish."));
        }

        try
        {
        var plan = await _planHandler.HandleAsync(cancellationToken);
        var settings = request.Sites.ToDictionary(setting => setting.SiteKey, StringComparer.OrdinalIgnoreCase);
        if (plan.Sites.Any(site => !settings.ContainsKey(site.SiteKey))
            || settings.Keys.Any(key => plan.Sites.All(site => !site.SiteKey.Equals(key, StringComparison.OrdinalIgnoreCase)))
            || plan.Sites.Any(site => settings[site.SiteKey].Mode == "bulk" && !site.SupportsBulk))
        {
            return CatalogResult<CatalogRefreshReport>.Fail(
                CatalogFailures.Validation("Strategies must match the current catalog sites and supported bulk capabilities. Refresh the preview."));
        }

        var results = new List<CatalogRefreshItemResult>(plan.TotalPlugins);
        foreach (var site in plan.Sites)
        {
            var setting = settings[site.SiteKey];
            var supported = site.Plugins.Where(candidate => candidate.Supported && candidate.SourceId.HasValue).ToArray();
            foreach (var candidate in site.Plugins.Where(candidate => !candidate.Supported || setting.Mode == "skip"))
            {
                results.Add(new CatalogRefreshItemResult(candidate.PluginId, candidate.Name, site.SiteKey,
                    "skipped", candidate.Supported ? "Skipped by operator." : "Version provider is unsupported."));
            }

            if (setting.Mode == "skip" || supported.Length == 0)
            {
                continue;
            }

            if (setting.Mode == "single")
            {
                for (var i = 0; i < supported.Length; i++)
                {
                    if (i > 0 && setting.IntervalMs > 0)
                    {
                        await Task.Delay(setting.IntervalMs, cancellationToken);
                    }

                    var candidate = supported[i];
                    try
                    {
                        var value = await _individualHandler.HandleAsync(
                            new RefreshPluginVersionCommand(candidate.PluginId), cancellationToken);
                        results.Add(new CatalogRefreshItemResult(candidate.PluginId, candidate.Name, site.SiteKey,
                            value.IsSuccess ? (value.Value!.WasUpdated ? "updated" : "unchanged") : "failed",
                            value.Failure?.Detail));

                        // Do not keep sending requests to a site that is throttling or denying access.
                        var detail = value.Failure?.Detail ?? string.Empty;
                        if (!value.IsSuccess
                            && (detail.Contains("HTTP 429", StringComparison.OrdinalIgnoreCase)
                                || detail.Contains("HTTP 403", StringComparison.OrdinalIgnoreCase)))
                        {
                            for (var remaining = i + 1; remaining < supported.Length; remaining++)
                            {
                                var next = supported[remaining];
                                results.Add(new CatalogRefreshItemResult(next.PluginId, next.Name, site.SiteKey,
                                    "skipped", "Remaining site requests paused after upstream 429/403."));
                            }

                            break;
                        }
                    }
                    catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                    {
                        await MarkFailedAsync(candidate.PluginId, cancellationToken);
                        results.Add(new CatalogRefreshItemResult(candidate.PluginId, candidate.Name, site.SiteKey,
                            "failed", exception.Message));
                    }
                }

                continue;
            }

            foreach (var candidate in supported.Where(item => !item.BulkSupported))
            {
                results.Add(new CatalogRefreshItemResult(candidate.PluginId, candidate.Name, site.SiteKey,
                    "skipped", "Bulk feed does not cover this source; select Individual requests to check it."));
            }

            supported = supported.Where(item => item.BulkSupported).ToArray();
            if (supported.Length == 0)
            {
                continue;
            }

            IReadOnlyDictionary<Guid, PluginVersionInfo> versions;
            try
            {
                versions = await _bulkLookup.LookupAsync(site.SiteKey,
                    supported.Select(candidate => new BulkVersionRequest(
                        candidate.PluginId, candidate.Name, candidate.SourceUrl!)).ToArray(), cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                // One failed upstream catalog request fails this provider, not other providers.
                foreach (var candidate in supported)
                {
                    await MarkFailedAsync(candidate.PluginId, cancellationToken);
                    results.Add(new CatalogRefreshItemResult(candidate.PluginId, candidate.Name, site.SiteKey,
                        "failed", exception.Message));
                }

                continue;
            }

            foreach (var candidate in supported)
            {
                if (!versions.TryGetValue(candidate.PluginId, out var latest)
                    || string.IsNullOrWhiteSpace(latest.Version)
                    || latest.Version.Length > Plugin.CurrentKnownVersionMaxLength)
                {
                    await MarkFailedAsync(candidate.PluginId, cancellationToken);
                    results.Add(new CatalogRefreshItemResult(candidate.PluginId, candidate.Name, site.SiteKey,
                        "failed", "No exact matching plugin with a usable version was found in the bulk response."));
                    continue;
                }

                var plugin = await _store.GetPluginForVersionRefreshAsync(candidate.PluginId, cancellationToken);
                if (plugin is null)
                {
                    results.Add(new CatalogRefreshItemResult(candidate.PluginId, candidate.Name, site.SiteKey,
                        "failed", "Plugin no longer exists."));
                    continue;
                }

                try
                {
                    var changed = plugin.UpdateVersionMetadata(
                        latest.Version, latest.PublishedDate, DateTimeOffset.UtcNow);
                    plugin.RecordVersionCheck(DateOnly.FromDateTime(DateTime.UtcNow));
                    await _store.SaveChangesAsync(cancellationToken);
                    results.Add(new CatalogRefreshItemResult(candidate.PluginId, candidate.Name, site.SiteKey,
                        changed ? "updated" : "unchanged", null));
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    await MarkFailedAsync(candidate.PluginId, cancellationToken);
                    results.Add(new CatalogRefreshItemResult(candidate.PluginId, candidate.Name, site.SiteKey,
                        "failed", exception.Message));
                }
            }
        }

        return CatalogResult<CatalogRefreshReport>.Success(new CatalogRefreshReport(
            plan.TotalPlugins,
            results.Count(item => item.Status == "updated"),
            results.Count(item => item.Status == "unchanged"),
            results.Count(item => item.Status == "failed"),
            results.Count(item => item.Status == "skipped"),
            results));
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task MarkFailedAsync(Guid pluginId, CancellationToken cancellationToken)
    {
        var plugin = await _store.GetPluginForVersionRefreshAsync(pluginId, cancellationToken);
        if (plugin is null)
        {
            return;
        }

        plugin.RecordVersionCheck(DateOnly.MinValue);
        await _store.SaveChangesAsync(cancellationToken);
    }
}
