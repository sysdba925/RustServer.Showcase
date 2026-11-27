using System.Net;
using System.Net.Sockets;
using RustServer.Updater.Api.Applications;
using RustServer.Updater.Api.Deployments;
using RustServer.Updater.Api.Operations;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace RustServer.Updater.Api.Cli;

public static class UpdaterApplicationConfiguration
{
    public static UpdaterNetworkSettings Read(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var addressText = configuration["RUSTSERVER_UPDATER_BIND_ADDRESS"];
        var portText = configuration["RUSTSERVER_UPDATER_PORT"];

        if (string.IsNullOrWhiteSpace(addressText) ||
            !IPAddress.TryParse(addressText, out var address) ||
            address.AddressFamily != AddressFamily.InterNetwork ||
            address.ToString() != addressText)
        {
            throw new InvalidOperationException(
                "RUSTSERVER_UPDATER_BIND_ADDRESS must be a canonical IPv4 address.");
        }

        if (!int.TryParse(portText, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var port) ||
            port is < 1 or > 65535)
        {
            throw new InvalidOperationException("RUSTSERVER_UPDATER_PORT must be between 1 and 65535.");
        }

        return new UpdaterNetworkSettings(address.ToString(), port);
    }

    public static void ValidateInstalledDependencies(IConfiguration configuration)
    {
        // Reuse existing service option checks and read-only registry/channel readers.
        // Do not initialize hosted services, touch deployment state, or create directories.
        var registryOptions = configuration.GetSection(ApplicationRegistryOptions.SectionName)
            .Get<ApplicationRegistryOptions>() ?? new ApplicationRegistryOptions();
        var channelOptions = configuration.GetSection(ReleaseChannelOptions.SectionName)
            .Get<ReleaseChannelOptions>() ?? new ReleaseChannelOptions();

        var packageOptions = configuration.GetSection(PackagePreparationOptions.SectionName)
            .Get<PackagePreparationOptions>() ?? new PackagePreparationOptions();
        var executorOptions = configuration.GetSection(DeploymentExecutorOptions.SectionName)
            .Get<DeploymentExecutorOptions>() ?? new DeploymentExecutorOptions();
        var operationOptions = configuration.GetSection(OperationStoreOptions.SectionName)
            .Get<OperationStoreOptions>() ?? new OperationStoreOptions();

        _ = new FileApplicationRegistry(Options.Create(registryOptions));
        _ = new FileReleaseChannelProvider(Options.Create(channelOptions));
        _ = new FileDeploymentExecutorClient(Options.Create(executorOptions));
        _ = new FileOperationStore(Options.Create(operationOptions), NullLogger<FileOperationStore>.Instance);
        PackagePreparationService.ValidateConfiguration(packageOptions);
    }
}

public sealed record UpdaterNetworkSettings(string BindAddress, int Port);
