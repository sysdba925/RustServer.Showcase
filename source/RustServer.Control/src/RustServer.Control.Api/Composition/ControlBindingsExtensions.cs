using RustServer.Control.Api.Infrastructure;
using RustServer.Control.Api.NetworkAccess;
using RustServer.Control.Api.Operations;
using RustServer.Control.Api.Permissions;
using RustServer.Control.Api.Releases;
using RustServer.Control.Api.Releases.ManualUpdate;
using RustServer.Control.Api.Servers;
using RustServer.Control.Api.StartupTracking;

namespace RustServer.Control.Api.Composition;

// Application composition root: each feature owns its own dependencies.
public static class ControlBindingsExtensions
{
    public static WebApplicationBuilder AddControlBindings(this WebApplicationBuilder builder)
    {
        var topology = ControlTopology.Read(builder.Configuration);
        builder.WebHost.UseUrls($"http://{topology.ControlBindHost}:{topology.ControlUrl.Port}");

        builder.Services.AddControlSerialization();
        builder.Services.AddProcessInfrastructure();
        builder.Services.AddPermissionsServices(topology.AuthUrl);
        builder.Services.AddReleaseApplyFeature();
        builder.Services.AddServerConfigurationServices(builder.Configuration);
        builder.Services.AddServerRuntimeServices(builder.Configuration);
        builder.Services.AddServerUpdateServices(builder.Configuration);
        builder.Services.AddStartupTrackingServices();
        builder.Services.AddRconServices(topology.RconGrpcUrl, topology.RconPort);
        builder.Services.AddOperationServices();
        builder.Services.AddManualUpdateFeature();
        builder.Services.AddNetworkAccessServices(builder.Configuration);

        return builder;
    }
}
