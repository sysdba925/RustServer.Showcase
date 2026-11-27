using RustServer.PluginCatalog.Api.Features.PluginCatalog;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Domain;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

public interface IVersionProvider
{
    bool CanHandle(Uri sourceUrl);

    Task<PluginVersionInfo?> GetLatestAsync(
        string pluginName,
        string sourceUrl,
        CancellationToken cancellationToken);
}

public sealed class VersionProviderOperationException : Exception
{
    public VersionProviderOperationException(
        CatalogFailure failure,
        Exception? innerException = null)
        : base(failure?.Detail, innerException)
    {
        Failure = failure ?? throw new ArgumentNullException(nameof(failure));
    }

    public CatalogFailure Failure { get; }
}
