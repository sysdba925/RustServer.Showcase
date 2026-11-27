using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace RustServer.PluginCatalog.Api.Infrastructure.Persistence.PostgreSql.Migrations;

// This is the only migration in the resettable development baseline.
// Recreate it when the EF model changes, then provision a fresh database.
[DbContext(typeof(PluginCatalogDbContext))]
[Migration("20261022000000_InitialCreate")]
public sealed class InitialCreate : Migration
{
    protected override void BuildTargetModel(ModelBuilder modelBuilder) =>
        PluginCatalogDbContextModelSnapshot.BuildInitialModel(modelBuilder);

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS citext;");
        migrationBuilder.CreateTable(
            name: "plugins",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                slug = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                script_name = table.Column<string>(type: "citext", nullable: true),
                description = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                author = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                notes = table.Column<string>(type: "text", nullable: true),
                source_description = table.Column<string>(type: "text", nullable: true),
                price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                current_known_version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                last_published_date = table.Column<DateOnly>(type: "date", nullable: true),
                last_checked_date = table.Column<DateOnly>(type: "date", nullable: false, defaultValueSql: "DATE '0001-01-01'"),
                icon_media_id = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("pk_plugins", x => x.id));

        migrationBuilder.CreateTable(
            name: "sites",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                base_url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true)
            },
            constraints: table => table.PrimaryKey("pk_sites", x => x.id));

        migrationBuilder.CreateTable(
            name: "tags",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "citext", maxLength: 200, nullable: false),
                color = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false)
            },
            constraints: table => table.PrimaryKey("pk_tags", x => x.id));

        migrationBuilder.CreateTable(
            name: "folders",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
            },
            constraints: table => table.PrimaryKey("pk_folders", x => x.id));

        migrationBuilder.CreateTable(
            name: "plugin_sources",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                plugin_id = table.Column<Guid>(type: "uuid", nullable: false),
                site_id = table.Column<Guid>(type: "uuid", nullable: true),
                url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_plugin_sources", x => x.id);
                table.ForeignKey("fk_plugin_sources_plugin", x => x.plugin_id, "plugins", "id", onDelete: ReferentialAction.Cascade);
                table.ForeignKey("fk_plugin_sources_site", x => x.site_id, "sites", "id", onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "plugin_media",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                plugin_id = table.Column<Guid>(type: "uuid", nullable: false),
                kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                caption = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                sort_order = table.Column<int>(type: "integer", nullable: false),
                storage_key = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                external_url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                content_type = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_plugin_media", x => x.id);
                table.UniqueConstraint("ak_plugin_media_plugin_id_id", x => new { x.plugin_id, x.id });
                table.ForeignKey("fk_plugin_media_plugin", x => x.plugin_id, "plugins", "id", onDelete: ReferentialAction.Cascade);
                table.CheckConstraint("ck_plugin_media_location",
                    "(storage_key IS NOT NULL AND btrim(storage_key) <> '' AND external_url IS NULL) OR (storage_key IS NULL AND external_url IS NOT NULL AND btrim(external_url) <> '')");
                table.CheckConstraint("ck_plugin_media_sort_order", "sort_order >= 0");
            });

        migrationBuilder.CreateTable(
            name: "plugin_tags",
            columns: table => new
            {
                plugin_id = table.Column<Guid>(type: "uuid", nullable: false),
                tag_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_plugin_tags", x => new { x.plugin_id, x.tag_id });
                table.ForeignKey("fk_plugin_tags_plugin", x => x.plugin_id, "plugins", "id", onDelete: ReferentialAction.Cascade);
                table.ForeignKey("fk_plugin_tags_tag", x => x.tag_id, "tags", "id", onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "plugin_folders",
            columns: table => new
            {
                plugin_id = table.Column<Guid>(type: "uuid", nullable: false),
                folder_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_plugin_folders", x => new { x.plugin_id, x.folder_id });
                table.ForeignKey("fk_plugin_folders_plugin", x => x.plugin_id, "plugins", "id", onDelete: ReferentialAction.Cascade);
                table.ForeignKey("fk_plugin_folders_folder", x => x.folder_id, "folders", "id", onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.AddForeignKey(
            name: "fk_plugins_icon_media",
            table: "plugins",
            columns: new[] { "id", "icon_media_id" },
            principalTable: "plugin_media",
            principalColumns: new[] { "plugin_id", "id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.CreateIndex("ux_tags_name", "tags", "name", unique: true);
        migrationBuilder.CreateIndex("ux_plugins_slug", "plugins", "slug", unique: true);
        migrationBuilder.CreateIndex("ux_plugins_script_name", "plugins", "script_name", unique: true);
        migrationBuilder.CreateIndex("ix_plugin_sources_site_id_plugin_id", "plugin_sources", new[] { "site_id", "plugin_id" });
        migrationBuilder.CreateIndex("ix_plugin_media_plugin_id_sort_order", "plugin_media", new[] { "plugin_id", "sort_order" });
        migrationBuilder.CreateIndex("ix_plugin_tags_tag_id_plugin_id", "plugin_tags", new[] { "tag_id", "plugin_id" });
        migrationBuilder.CreateIndex("ix_plugin_folders_folder_id_plugin_id", "plugin_folders", new[] { "folder_id", "plugin_id" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey("fk_plugins_icon_media", "plugins");
        migrationBuilder.DropTable("plugin_folders");
        migrationBuilder.DropTable("plugin_tags");
        migrationBuilder.DropTable("plugin_media");
        migrationBuilder.DropTable("plugin_sources");
        migrationBuilder.DropTable("folders");
        migrationBuilder.DropTable("tags");
        migrationBuilder.DropTable("sites");
        migrationBuilder.DropTable("plugins");
    }
}
