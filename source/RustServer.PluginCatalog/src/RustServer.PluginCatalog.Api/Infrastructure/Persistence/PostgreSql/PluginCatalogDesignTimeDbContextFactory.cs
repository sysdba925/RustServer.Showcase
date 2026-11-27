using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace RustServer.PluginCatalog.Api.Infrastructure.Persistence.PostgreSql;

/// <summary>
/// Used only by dotnet-ef to regenerate the single InitialCreate migration.
/// Does not connect to the database during model scaffolding.
/// </summary>
public sealed class PluginCatalogDesignTimeDbContextFactory : IDesignTimeDbContextFactory<PluginCatalogDbContext>
{
    public PluginCatalogDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__PluginCatalog");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Set ConnectionStrings__PluginCatalog to the dedicated Development PostgreSQL database for dotnet-ef.");
        }

        var options = new DbContextOptionsBuilder<PluginCatalogDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new PluginCatalogDbContext(options);
    }
}
