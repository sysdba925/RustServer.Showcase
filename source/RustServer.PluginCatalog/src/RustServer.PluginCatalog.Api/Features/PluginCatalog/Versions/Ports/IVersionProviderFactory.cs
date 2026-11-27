namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.Versions.Ports;

public interface IVersionProviderFactory
{
    IVersionProvider? Create(Uri sourceUrl);
}
