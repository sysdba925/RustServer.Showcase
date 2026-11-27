using Microsoft.EntityFrameworkCore.Storage;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Ports;

namespace RustServer.PluginCatalog.Api.Infrastructure.Persistence.PostgreSql;

internal sealed class PostgreSqlCatalogImportUnit : ICatalogImportUnit
{
    private readonly IDbContextTransaction? _transaction;

    public PostgreSqlCatalogImportUnit(IDbContextTransaction? transaction)
    {
        _transaction = transaction;
    }

    public Task CommitAsync(CancellationToken cancellationToken) =>
        _transaction?.CommitAsync(cancellationToken) ?? Task.CompletedTask;

    public ValueTask DisposeAsync() =>
        _transaction?.DisposeAsync() ?? ValueTask.CompletedTask;
}
