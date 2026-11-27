using Microsoft.EntityFrameworkCore;
using RustServer.PluginCatalog.Api.Infrastructure.Persistence.PostgreSql;
using RustServer.PluginCatalog.Api.Features.PluginCatalog.Ports;

namespace RustServer.PluginCatalog.Api.CompositionRoot;

public static class CatalogDatabaseInitialization
{
    public static async Task EnsureCreatedAsync(
        IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PluginCatalogDbContext>();
        await context.Database.EnsureCreatedAsync(cancellationToken);

        var readiness = scope.ServiceProvider.GetRequiredService<IPluginCatalogDatabaseReadinessProbe>();
        await readiness.VerifyReadyAsync(cancellationToken);
    }
}
