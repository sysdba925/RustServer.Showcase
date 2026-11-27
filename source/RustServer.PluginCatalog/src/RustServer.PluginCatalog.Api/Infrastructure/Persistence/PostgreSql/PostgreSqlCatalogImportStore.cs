using Microsoft.EntityFrameworkCore;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Ports;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Organization.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Sites.Domain;

namespace RustServer.PluginCatalog.Api.Infrastructure.Persistence.PostgreSql;

// PostgreSQL adapter implements only existence checks, inserts and transaction boundaries.
internal sealed class PostgreSqlCatalogImportStore : ICatalogImportStore
{
    private readonly PluginCatalogDbContext _db;

    public PostgreSqlCatalogImportStore(PluginCatalogDbContext db)
    {
        _db = db;
    }

    public Task<bool> SiteExistsAsync(Guid id, CancellationToken cancellationToken) =>
        _db.Sites.AsNoTracking().AnyAsync(site => site.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Tag>> ListTagsAsync(CancellationToken cancellationToken) =>
        await _db.Set<Tag>().AsNoTracking().OrderBy(tag => tag.Id).ToListAsync(cancellationToken);

    public Task<bool> FolderExistsAsync(Guid id, CancellationToken cancellationToken) =>
        _db.Set<Folder>().AsNoTracking().AnyAsync(folder => folder.Id == id, cancellationToken);

    public Task<bool> PluginExistsAsync(Guid id, string slug, string? scriptName, CancellationToken cancellationToken) =>
        _db.Plugins.AsNoTracking().AnyAsync(plugin => plugin.Id == id || plugin.Slug == slug
            || (scriptName != null && plugin.ScriptName != null
                && plugin.ScriptName.ToLower() == scriptName.ToLower()), cancellationToken);

    public async Task InsertSiteAsync(Site site, CancellationToken cancellationToken)
    {
        _db.Sites.Add(site);
        await SaveAndDetachAsync(cancellationToken);
    }

    public async Task InsertTagAsync(Tag tag, CancellationToken cancellationToken)
    {
        _db.Set<Tag>().Add(tag);
        await SaveAndDetachAsync(cancellationToken);
    }

    public async Task InsertFolderAsync(Folder folder, CancellationToken cancellationToken)
    {
        _db.Set<Folder>().Add(folder);
        await SaveAndDetachAsync(cancellationToken);
    }

    public async Task<ICatalogImportUnit> BeginPluginUnitAsync(CancellationToken cancellationToken)
    {
        var transaction = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        return new PostgreSqlCatalogImportUnit(transaction);
    }

    public async Task InsertPluginAsync(Plugin plugin, CancellationToken cancellationToken)
    {
        try
        {
            MarkExistingClassifications(plugin);
            await InsertPluginGraphAsync(plugin, cancellationToken);
        }
        finally
        {
            _db.ChangeTracker.Clear();
        }
    }

    private void MarkExistingClassifications(Plugin plugin)
    {
        // These records were inserted earlier or already exist; the plugin adds only join rows.
        foreach (var tag in plugin.Tags)
        {
            if (_db.Entry(tag).State == EntityState.Detached)
            {
                _db.Entry(tag).State = EntityState.Unchanged;
            }
        }

        foreach (var folder in plugin.Folders)
        {
            if (_db.Entry(folder).State == EntityState.Detached)
            {
                _db.Entry(folder).State = EntityState.Unchanged;
            }
        }
    }

    private async Task InsertPluginGraphAsync(Plugin plugin, CancellationToken cancellationToken)
    {
        // The icon FK points to a media row inserted with the plugin, so set it in a second step.
        var icon = plugin.IconMedia;
        if (icon is not null)
        {
            plugin.SetIcon(null);
        }

        _db.Plugins.Add(plugin);
        await _db.SaveChangesAsync(cancellationToken);

        if (icon is not null)
        {
            plugin.SetIcon(icon);
            await _db.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task SaveAndDetachAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            _db.ChangeTracker.Clear();
        }
    }
}
