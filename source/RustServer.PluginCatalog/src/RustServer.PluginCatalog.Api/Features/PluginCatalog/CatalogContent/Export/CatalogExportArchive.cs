namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Export;

public sealed class CatalogExportArchive : IDisposable
{
    private readonly string _temporaryPath;
    private bool _disposed;

    public CatalogExportArchive(Stream content, string temporaryPath)
    {
        Content = content ?? throw new ArgumentNullException(nameof(content));
        _temporaryPath = temporaryPath ?? throw new ArgumentNullException(nameof(temporaryPath));
    }

    public Stream Content { get; }

    public string ContentType => "application/zip";

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Content.Dispose();
        File.Delete(_temporaryPath);
    }
}
