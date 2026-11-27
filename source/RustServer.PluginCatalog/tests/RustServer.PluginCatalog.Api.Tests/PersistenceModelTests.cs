using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Domain;
using RustServer.PluginCatalog.Api.Infrastructure.Persistence.PostgreSql;

namespace RustServer.PluginCatalog.Api.Tests;

public sealed class PersistenceModelTests
{
    [Fact]
    public async Task ModelStoresAndReadsLinkedCatalogEntities()
    {
        var options = new DbContextOptionsBuilder<PluginCatalogDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;

        var pluginId = Guid.NewGuid();
        var media = new PluginMedia(
            Guid.NewGuid(),
            pluginId,
            PluginMediaKind.Icon,
            "Primary icon",
            0,
            $"media/{pluginId}/icon/original.png",
            null,
            "image/png");
        var plugin = new Plugin(
            pluginId,
            "Sample Plugin",
            "Sample-Plugin",
            "Sample catalog entry.",
            "1.2.3",
            new DateOnly(2026, 10, 1),
            new DateTimeOffset(2026, 10, 2, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 10, 2, 0, 0, 0, TimeSpan.Zero));
        var source = new PluginSource(
            Guid.NewGuid(),
            pluginId,
            null,
            "https://github.com/example/sample-plugin",
            null);

        plugin.AddMedia(media);
        plugin.SetIcon(media);
        plugin.AddSource(source);

        await using var context = new PluginCatalogDbContext(options);
        context.Plugins.Add(plugin);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.Plugins
            .Include(item => item.Sources)
            .Include(item => item.Media)
            .SingleAsync(item => item.Id == pluginId);

        Assert.Equal("sample-plugin", stored.Slug);
        Assert.Equal("SamplePlugin", stored.ScriptName);
        Assert.Equal(DateOnly.MinValue, stored.LastCheckedDate);
        Assert.Equal("0001-01-01", stored.LastCheckedDate.ToString("yyyy-MM-dd"));
        Assert.Equal(media.Id, stored.IconMediaId);
        Assert.Single(stored.Sources);
        Assert.Single(stored.Media);

        var postgreSqlOptions = new DbContextOptionsBuilder<PluginCatalogDbContext>()
            .UseNpgsql("Host=localhost;Database=not_used;Username=not_used")
            .Options;
        await using var postgreSqlContext = new PluginCatalogDbContext(postgreSqlOptions);
        var schemaSql = postgreSqlContext.Database.GenerateCreateScript();

        Assert.Contains("CREATE TABLE plugins", schemaSql, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE plugin_sources", schemaSql, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE plugin_media", schemaSql, StringComparison.Ordinal);
        Assert.Contains("last_checked_date", schemaSql, StringComparison.Ordinal);
        Assert.Contains("script_name", schemaSql, StringComparison.Ordinal);
        Assert.Contains("ux_plugins_script_name", schemaSql, StringComparison.Ordinal);
        Assert.Contains("ux_tags_name", schemaSql, StringComparison.Ordinal);
        Assert.Contains("citext", schemaSql, StringComparison.OrdinalIgnoreCase);
        foreach (var column in new[] { "author", "notes", "source_description", "price", "currency", "plugin_tags", "plugin_folders", "tag_id", "folder_id" })
        {
            Assert.Contains(column, schemaSql, StringComparison.Ordinal);
        }
        var migrations = postgreSqlContext.Database.GetMigrations().ToArray();
        Assert.Single(migrations);
        Assert.EndsWith("_InitialCreate", migrations[0], StringComparison.Ordinal);
        var migrationSql = postgreSqlContext.Database.GetService<IMigrator>().GenerateScript();
        Assert.Contains("last_checked_date", migrationSql, StringComparison.Ordinal);
        Assert.Contains("script_name", migrationSql, StringComparison.Ordinal);
        Assert.Contains("ux_plugins_script_name", migrationSql, StringComparison.Ordinal);
        Assert.Contains("ux_tags_name", migrationSql, StringComparison.Ordinal);
        Assert.Contains("fk_plugins_icon_media", migrationSql, StringComparison.Ordinal);
        Assert.Contains("__EFMigrationsHistory", migrationSql, StringComparison.Ordinal);
    }
}
