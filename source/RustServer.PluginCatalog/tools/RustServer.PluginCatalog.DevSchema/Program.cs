using Microsoft.EntityFrameworkCore;
using RustServer.PluginCatalog.Api.Infrastructure.Persistence.PostgreSql;

var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
    ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");

if (!string.Equals(environment, "Development", StringComparison.OrdinalIgnoreCase))
{
    throw new InvalidOperationException(
        "Development schema initialization requires DOTNET_ENVIRONMENT or ASPNETCORE_ENVIRONMENT to be Development.");
}

var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__PluginCatalog");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Set ConnectionStrings__PluginCatalog for the dedicated development database before running this tool.");
}

var options = new DbContextOptionsBuilder<PluginCatalogDbContext>()
    .UseNpgsql(connectionString)
    .Options;

await using var context = new PluginCatalogDbContext(options);
// Only a dedicated Development database is allowed. EF migrations record
// __EFMigrationsHistory; EnsureCreated would prevent later migration checks.
await context.Database.MigrateAsync();
Console.WriteLine("Development Catalog InitialCreate is applied.");
