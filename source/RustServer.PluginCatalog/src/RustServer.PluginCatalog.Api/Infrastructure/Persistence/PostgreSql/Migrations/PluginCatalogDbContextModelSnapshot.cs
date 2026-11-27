using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Organization.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Plugins.Domain;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Sites.Domain;

namespace RustServer.PluginCatalog.Api.Infrastructure.Persistence.PostgreSql.Migrations;

// Frozen baseline of the single InitialCreate migration. Regenerate it together
// with InitialCreate when deliberately resetting the development database.
[DbContext(typeof(PluginCatalogDbContext))]
public sealed class PluginCatalogDbContextModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder) => BuildInitialModel(modelBuilder);

    internal static void BuildInitialModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasAnnotation("ProductVersion", "10.0.12");
        modelBuilder.HasPostgresExtension("citext");

        modelBuilder.Entity<Site>(b =>
        {
            b.ToTable("sites");
            b.HasKey(x => x.Id).HasName("pk_sites");
            b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(x => x.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
            b.Property(x => x.BaseUrl).HasColumnName("base_url").HasMaxLength(2048);
        });

        modelBuilder.Entity<Plugin>(b =>
        {
            b.ToTable("plugins");
            b.HasKey(x => x.Id).HasName("pk_plugins");
            b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(x => x.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
            b.Property(x => x.ScriptName).HasColumnName("script_name").HasColumnType("citext");
            b.Property(x => x.Slug).HasColumnName("slug").HasMaxLength(160).IsRequired();
            b.Property(x => x.Description).HasColumnName("description").HasMaxLength(8000);
            b.Property(x => x.Author).HasColumnName("author").HasMaxLength(200);
            b.Property(x => x.Notes).HasColumnName("notes");
            b.Property(x => x.SourceDescription).HasColumnName("source_description");
            b.Property(x => x.Price).HasColumnName("price").HasPrecision(18, 2);
            b.Property(x => x.Currency).HasColumnName("currency").HasMaxLength(3);
            b.Property(x => x.CurrentKnownVersion).HasColumnName("current_known_version").HasMaxLength(100);
            b.Property(x => x.LastPublishedDate).HasColumnName("last_published_date").HasColumnType("date");
            b.Property(x => x.LastCheckedDate).HasColumnName("last_checked_date").HasColumnType("date")
                .HasDefaultValue(DateOnly.MinValue).IsRequired();
            b.Property(x => x.IconMediaId).HasColumnName("icon_media_id");
            b.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
            b.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone").IsRequired();
            b.HasIndex(x => x.Slug).IsUnique().HasDatabaseName("ux_plugins_slug");
            b.HasIndex(x => x.ScriptName).IsUnique().HasDatabaseName("ux_plugins_script_name");
            b.HasOne(x => x.IconMedia).WithMany()
                .HasForeignKey(x => new { x.Id, x.IconMediaId })
                .HasPrincipalKey(m => new { m.PluginId, m.Id })
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_plugins_icon_media");
        });

        modelBuilder.Entity<PluginSource>(b =>
        {
            b.ToTable("plugin_sources");
            b.HasKey(x => x.Id).HasName("pk_plugin_sources");
            b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(x => x.PluginId).HasColumnName("plugin_id").IsRequired();
            b.Property(x => x.SiteId).HasColumnName("site_id");
            b.Property(x => x.Url).HasColumnName("url").HasMaxLength(2048).IsRequired();
            b.Property(x => x.Label).HasColumnName("label").HasMaxLength(200);
            b.HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId)
                .OnDelete(DeleteBehavior.SetNull).HasConstraintName("fk_plugin_sources_site");
            b.HasOne(x => x.Plugin).WithMany(x => x.Sources).HasForeignKey(x => x.PluginId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_plugin_sources_plugin");
            b.HasIndex(x => new { x.SiteId, x.PluginId })
                .HasDatabaseName("ix_plugin_sources_site_id_plugin_id");
        });

        modelBuilder.Entity<PluginMedia>(b =>
        {
            b.ToTable("plugin_media", table =>
            {
                table.HasCheckConstraint("ck_plugin_media_location",
                    "(storage_key IS NOT NULL AND btrim(storage_key) <> '' AND external_url IS NULL) OR (storage_key IS NULL AND external_url IS NOT NULL AND btrim(external_url) <> '')");
                table.HasCheckConstraint("ck_plugin_media_sort_order", "sort_order >= 0");
            });
            b.HasKey(x => x.Id).HasName("pk_plugin_media");
            b.HasAlternateKey(x => new { x.PluginId, x.Id })
                .HasName("ak_plugin_media_plugin_id_id");
            b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(x => x.PluginId).HasColumnName("plugin_id").IsRequired();
            b.Property(x => x.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(32).IsRequired();
            b.Property(x => x.Caption).HasColumnName("caption").HasMaxLength(500);
            b.Property(x => x.SortOrder).HasColumnName("sort_order").IsRequired();
            b.Property(x => x.StorageKey).HasColumnName("storage_key").HasMaxLength(1024);
            b.Property(x => x.ExternalUrl).HasColumnName("external_url").HasMaxLength(2048);
            b.Property(x => x.ContentType).HasColumnName("content_type").HasMaxLength(255);
            b.HasOne(x => x.Plugin).WithMany(x => x.Media).HasForeignKey(x => x.PluginId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_plugin_media_plugin");
            b.HasIndex(x => new { x.PluginId, x.SortOrder })
                .HasDatabaseName("ix_plugin_media_plugin_id_sort_order");
        });

        modelBuilder.Entity<Tag>(b =>
        {
            b.ToTable("tags");
            b.HasKey(x => x.Id).HasName("pk_tags");
            b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(x => x.Name).HasColumnName("name").HasColumnType("citext").HasMaxLength(200).IsRequired();
            b.Property(x => x.Color).HasColumnName("color").HasMaxLength(7).IsRequired();
            b.HasIndex(x => x.Name).IsUnique().HasDatabaseName("ux_tags_name");
        });

        modelBuilder.Entity<Folder>(b =>
        {
            b.ToTable("folders");
            b.HasKey(x => x.Id).HasName("pk_folders");
            b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(x => x.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
        });

        modelBuilder.Entity<Plugin>().HasMany(x => x.Tags).WithMany().UsingEntity<Dictionary<string, object>>(
            "plugin_tags",
            r => r.HasOne<Tag>().WithMany().HasForeignKey("tag_id")
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_plugin_tags_tag"),
            left => left.HasOne<Plugin>().WithMany().HasForeignKey("plugin_id")
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_plugin_tags_plugin"),
            join =>
            {
                join.ToTable("plugin_tags");
                join.HasKey("plugin_id", "tag_id").HasName("pk_plugin_tags");
                join.HasIndex("tag_id", "plugin_id").HasDatabaseName("ix_plugin_tags_tag_id_plugin_id");
            });

        modelBuilder.Entity<Plugin>().HasMany(x => x.Folders).WithMany().UsingEntity<Dictionary<string, object>>(
            "plugin_folders",
            r => r.HasOne<Folder>().WithMany().HasForeignKey("folder_id")
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_plugin_folders_folder"),
            left => left.HasOne<Plugin>().WithMany().HasForeignKey("plugin_id")
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_plugin_folders_plugin"),
            join =>
            {
                join.ToTable("plugin_folders");
                join.HasKey("plugin_id", "folder_id").HasName("pk_plugin_folders");
                join.HasIndex("folder_id", "plugin_id").HasDatabaseName("ix_plugin_folders_folder_id_plugin_id");
            });
    }
}
