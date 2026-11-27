using RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions;

public sealed class VersionProviderFactory(
    IEnumerable<IVersionProvider> providers) : IVersionProviderFactory
{
    public IVersionProvider? Create(Uri sourceUrl)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);

        return providers.FirstOrDefault(provider => provider.CanHandle(sourceUrl));
    }
}
