using RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Commands;

public sealed record RefreshPluginVersionCommand(Guid PluginId);

public sealed record RefreshPluginVersionResult(
    Guid PluginId,
    Guid SourceId,
    string? PreviousVersion,
    string LatestVersion,
    DateOnly? PublishedDate,
    DateOnly LastCheckedDate,
    bool WasUpdated);

public sealed class RefreshPluginVersionHandler(
    IPluginCatalogStore store,
    IVersionProviderFactory providerFactory)
{
    private readonly IPluginCatalogStore _store = store;
    private readonly IVersionProviderFactory _providerFactory = providerFactory;

    public async Task<CatalogResult<RefreshPluginVersionResult>> HandleAsync(
        RefreshPluginVersionCommand command,
        CancellationToken cancellationToken)
    {
        var plugin = await _store.GetPluginForVersionRefreshAsync(command.PluginId, cancellationToken);
        if (plugin is null)
        {
            return CatalogResult<RefreshPluginVersionResult>.Fail(CatalogFailures.PluginNotFound());
        }

        var source = (await _store.GetSourcesAsync(plugin.Id, cancellationToken)).FirstOrDefault();
        if (source is null)
        {
            return await FailRefreshAsync(plugin, CatalogFailures.PluginHasNoSources(), cancellationToken);
        }

        if (!Uri.TryCreate(source.Url, UriKind.Absolute, out var sourceUrl))
        {
            return await FailRefreshAsync(plugin, CatalogFailures.VersionProviderNotSupported(), cancellationToken);
        }

        var provider = _providerFactory.Create(sourceUrl);
        if (provider is null)
        {
            return await FailRefreshAsync(plugin, CatalogFailures.VersionProviderNotSupported(), cancellationToken);
        }

        PluginVersionInfo? versionInfo;
        try
        {
            versionInfo = await provider.GetLatestAsync(
                plugin.Name,
                source.Url,
                cancellationToken);
        }
        catch (VersionProviderOperationException exception)
        {
            return await FailRefreshAsync(plugin, exception.Failure, cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Keep the failure visible even if a provider throws unexpectedly.
            plugin.RecordVersionCheck(DateOnly.MinValue);
            await _store.SaveChangesAsync(cancellationToken);
            throw;
        }

        if (!HasUsableVersion(versionInfo))
        {
            return await FailRefreshAsync(plugin, CatalogFailures.VersionProviderReturnedNoUsableVersion(), cancellationToken);
        }

        var previousVersion = plugin.CurrentKnownVersion;
        bool wasUpdated;
        try
        {
            wasUpdated = plugin.UpdateVersionMetadata(
                versionInfo!.Version,
                versionInfo.PublishedDate,
                DateTimeOffset.UtcNow);
        }
        catch (ArgumentException)
        {
            return await FailRefreshAsync(plugin, CatalogFailures.VersionProviderReturnedNoUsableVersion(), cancellationToken);
        }

        // Only a successful lookup records the current check date, even when
        // the known version did not change.
        plugin.RecordVersionCheck(DateOnly.FromDateTime(DateTime.UtcNow));
        await _store.SaveChangesAsync(cancellationToken);

        return CatalogResult<RefreshPluginVersionResult>.Success(
            new RefreshPluginVersionResult(
                plugin.Id,
                source.Id,
                previousVersion,
                plugin.CurrentKnownVersion!,
                plugin.LastPublishedDate,
                plugin.LastCheckedDate,
                wasUpdated));
    }

    private async Task<CatalogResult<RefreshPluginVersionResult>> FailRefreshAsync(
        Plugin plugin,
        CatalogFailure failure,
        CancellationToken cancellationToken)
    {
        plugin.RecordVersionCheck(DateOnly.MinValue);
        await _store.SaveChangesAsync(cancellationToken);
        return CatalogResult<RefreshPluginVersionResult>.Fail(failure);
    }

    private static bool HasUsableVersion(PluginVersionInfo? versionInfo) =>
        !string.IsNullOrWhiteSpace(versionInfo?.Version)
        && versionInfo.Version.Trim().Length <= Plugin.CurrentKnownVersionMaxLength;
}
