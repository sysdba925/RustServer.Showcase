using Microsoft.EntityFrameworkCore;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Ports;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Organization.Domain;

namespace RustServer.PluginCatalog.Api.Infrastructure.Persistence.PostgreSql;

internal sealed class PostgreSqlCatalogWipeStore(PluginCatalogDbContext db) : ICatalogWipeStore
{
    private readonly PluginCatalogDbContext _db = db;

    public async Task ClearAsync(CancellationToken cancellationToken)
    {
        // EF Core owns the complete data reset; no raw SQL, schema changes,
        // migrations, DB creation or provisioning are part of Wipe.
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);

        await _db.Set<Dictionary<string, object>>("plugin_tags").ExecuteDeleteAsync(cancellationToken);
        await _db.Set<Dictionary<string, object>>("plugin_folders").ExecuteDeleteAsync(cancellationToken);
        await _db.PluginSources.ExecuteDeleteAsync(cancellationToken);

        // Plugin.IconMediaId has a restrictive FK to plugin_media. Break that
        // optional relationship before removing media, still within this transaction.
        await _db.Plugins
            .Where(plugin => plugin.IconMediaId != null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(plugin => plugin.IconMediaId, (Guid?)null),
                cancellationToken);

        await _db.PluginMedia.ExecuteDeleteAsync(cancellationToken);
        await _db.Plugins.ExecuteDeleteAsync(cancellationToken);
        await _db.Sites.ExecuteDeleteAsync(cancellationToken);
        await _db.Set<Tag>().ExecuteDeleteAsync(cancellationToken);
        await _db.Set<Folder>().ExecuteDeleteAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        _db.ChangeTracker.Clear();
    }
}
