using Microsoft.EntityFrameworkCore;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Organization.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Sites.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Ports;
using System.Data;
using System.Text.Json;

namespace RustServer.PluginCatalog.Api.Infrastructure.Persistence.PostgreSql;

public sealed class PostgreSqlCatalogExportReader : ICatalogExportReader
{
    private const string PostgreSqlProviderName = "Npgsql.EntityFrameworkCore.PostgreSQL";
    private readonly PluginCatalogDbContext _dbContext;

    public PostgreSqlCatalogExportReader(PluginCatalogDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<CatalogContentDocument> ReadSnapshotAsync(CancellationToken cancellationToken)
    {
        if (!string.Equals(_dbContext.Database.ProviderName, PostgreSqlProviderName, StringComparison.Ordinal))
        {
            return await ReadSnapshotCoreAsync(cancellationToken);
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);
        var snapshot = await ReadSnapshotCoreAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return snapshot;
    }

    private async Task<CatalogContentDocument> ReadSnapshotCoreAsync(CancellationToken cancellationToken)
    {
        var plugins = await _dbContext.Plugins
            .AsNoTracking()
            .OrderBy(plugin => plugin.Id)
            .ToListAsync(cancellationToken);
        var sources = await _dbContext.PluginSources
            .AsNoTracking()
            .OrderBy(source => source.Id)
            .ToListAsync(cancellationToken);
        var media = await _dbContext.PluginMedia
            .AsNoTracking()
            .OrderBy(item => item.PluginId)
            .ThenBy(item => item.SortOrder)
            .ThenBy(item => item.Id)
            .ToListAsync(cancellationToken);
        var sites = await _dbContext.Sites
            .AsNoTracking()
            .OrderBy(site => site.Id)
            .ToListAsync(cancellationToken);
        var tags = await _dbContext.Set<Tag>()
            .AsNoTracking()
            .OrderBy(tag => tag.Id)
            .ToListAsync(cancellationToken);
        var folders = await _dbContext.Set<Folder>()
            .AsNoTracking()
            .OrderBy(folder => folder.Id)
            .ToListAsync(cancellationToken);
        var pluginTags = await _dbContext.Set<Dictionary<string, object>>("plugin_tags")
            .AsNoTracking()
            .OrderBy(link => EF.Property<Guid>(link, "plugin_id"))
            .ThenBy(link => EF.Property<Guid>(link, "tag_id"))
            .Select(link => new
            {
                PluginId = EF.Property<Guid>(link, "plugin_id"),
                TagId = EF.Property<Guid>(link, "tag_id")
            })
            .ToListAsync(cancellationToken);
        var pluginFolders = await _dbContext.Set<Dictionary<string, object>>("plugin_folders")
            .AsNoTracking()
            .OrderBy(link => EF.Property<Guid>(link, "plugin_id"))
            .ThenBy(link => EF.Property<Guid>(link, "folder_id"))
            .Select(link => new
            {
                PluginId = EF.Property<Guid>(link, "plugin_id"),
                FolderId = EF.Property<Guid>(link, "folder_id")
            })
            .ToListAsync(cancellationToken);

        var document = new CatalogContentDocument
        {
            Plugins = plugins.Select(CreatePluginRecord).ToList(),
            PluginSources = sources.Select(CreatePluginSourceRecord).ToList(),
            PluginMedia = media.Select(CreatePluginMediaRecord).ToList(),
            Sites = sites.Select(CreateSiteRecord).ToList(),
            Tags = tags.Select(CreateTagRecord).ToList(),
            Folders = folders.Select(CreateFolderRecord).ToList(),
            PluginTags = pluginTags
                .Select(link => CreateAssociationRecord(link.PluginId, "tag_id", link.TagId))
                .ToList(),
            PluginFolders = pluginFolders
                .Select(link => CreateAssociationRecord(link.PluginId, "folder_id", link.FolderId))
                .ToList()
        };
        return document;
    }

    private static CatalogContentRecord CreatePluginRecord(Plugin plugin) => CreateRecord(
        ("id", JsonSerializer.SerializeToElement(plugin.Id)),
        ("name", JsonSerializer.SerializeToElement(plugin.Name)),
        ("script_name", JsonSerializer.SerializeToElement(plugin.ScriptName)),
        ("slug", JsonSerializer.SerializeToElement(plugin.Slug)),
        ("description", JsonSerializer.SerializeToElement(plugin.Description)),
        ("author", JsonSerializer.SerializeToElement(plugin.Author)),
        ("notes", JsonSerializer.SerializeToElement(plugin.Notes)),
        ("source_description", JsonSerializer.SerializeToElement(plugin.SourceDescription)),
        ("price", JsonSerializer.SerializeToElement(plugin.Price)),
        ("currency", JsonSerializer.SerializeToElement(plugin.Currency)),
        ("current_known_version", JsonSerializer.SerializeToElement(plugin.CurrentKnownVersion)),
        ("last_published_date", JsonSerializer.SerializeToElement(plugin.LastPublishedDate)),
        ("last_checked_date", JsonSerializer.SerializeToElement(plugin.LastCheckedDate)),
        ("icon_media_id", JsonSerializer.SerializeToElement(plugin.IconMediaId)),
        ("created_at", JsonSerializer.SerializeToElement(plugin.CreatedAt)),
        ("updated_at", JsonSerializer.SerializeToElement(plugin.UpdatedAt)));

    private static CatalogContentRecord CreatePluginSourceRecord(PluginSource source) => CreateRecord(
        ("id", JsonSerializer.SerializeToElement(source.Id)),
        ("plugin_id", JsonSerializer.SerializeToElement(source.PluginId)),
        ("site_id", JsonSerializer.SerializeToElement(source.SiteId)),
        ("url", JsonSerializer.SerializeToElement(source.Url)),
        ("label", JsonSerializer.SerializeToElement(source.Label)));

    private static CatalogContentRecord CreatePluginMediaRecord(PluginMedia media) => CreateRecord(
        ("id", JsonSerializer.SerializeToElement(media.Id)),
        ("plugin_id", JsonSerializer.SerializeToElement(media.PluginId)),
        ("kind", JsonSerializer.SerializeToElement(media.Kind.ToString())),
        ("caption", JsonSerializer.SerializeToElement(media.Caption)),
        ("sort_order", JsonSerializer.SerializeToElement(media.SortOrder)),
        ("storage_key", JsonSerializer.SerializeToElement(media.StorageKey)),
        ("external_url", JsonSerializer.SerializeToElement(media.ExternalUrl)),
        ("content_type", JsonSerializer.SerializeToElement(media.ContentType)));

    private static CatalogContentRecord CreateSiteRecord(Site site) => CreateRecord(
        ("id", JsonSerializer.SerializeToElement(site.Id)),
        ("name", JsonSerializer.SerializeToElement(site.Name)),
        ("base_url", JsonSerializer.SerializeToElement(site.BaseUrl)));

    private static CatalogContentRecord CreateTagRecord(Tag tag) => CreateRecord(
        ("id", JsonSerializer.SerializeToElement(tag.Id)),
        ("name", JsonSerializer.SerializeToElement(tag.Name)),
        ("color", JsonSerializer.SerializeToElement(tag.Color)));

    private static CatalogContentRecord CreateFolderRecord(Folder folder) => CreateRecord(
        ("id", JsonSerializer.SerializeToElement(folder.Id)),
        ("name", JsonSerializer.SerializeToElement(folder.Name)));

    private static CatalogContentRecord CreateAssociationRecord(
        Guid pluginId,
        string associationColumnName,
        Guid associationId) => CreateRecord(
        ("plugin_id", JsonSerializer.SerializeToElement(pluginId)),
        (associationColumnName, JsonSerializer.SerializeToElement(associationId)));

    private static CatalogContentRecord CreateRecord(
        params (string Name, JsonElement Value)[] fields)
    {
        var record = new CatalogContentRecord();
        foreach (var (name, value) in fields)
        {
            record.Fields.Add(name, value);
        }

        return record;
    }
}
