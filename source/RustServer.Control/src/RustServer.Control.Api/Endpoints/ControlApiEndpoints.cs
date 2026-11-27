using RustServer.Control.Api.NetworkAccess;
using RustServer.Control.Api.Permissions;
using RustServer.Control.Api.Releases;

namespace RustServer.Control.Api.Endpoints;

public static class ControlApiEndpoints
{
    public static WebApplication MapControlEndpoints(this WebApplication app)
    {
        app.MapReleaseManagementEndpoints();

        app.MapGet("/health", () => Results.Ok())
            .WithName("GetHealth")
            .WithSummary("Reports that the Control API is responding.")
            .Produces(StatusCodes.Status200OK);

        var server = app.MapGroup("/api/server");
        server.MapServerCommandEndpoints(app.Environment.IsDevelopment());
        server.MapServerStatusEndpoint();
        server.MapServerConfigurationEndpoints();
        server.MapNetworkAccessEndpoints();
        server.MapPermissionsEndpoints();
        server.MapStartupTrackingEndpoints();
        server.MapServerLifecycleEndpoints();
        server.MapServerWipeEndpoints();
        server.MapServerUpdateEndpoints();

        app.MapOxideUpdateEndpoints();
        app.MapOperationStatusEndpoints();

        return app;
    }
}
