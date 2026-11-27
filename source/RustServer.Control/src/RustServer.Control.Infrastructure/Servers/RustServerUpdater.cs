using RustServer.Control.Application.Processes;
using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Application.Servers;
using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Infrastructure.Servers;

public sealed class RustServerUpdater : IRustServerUpdater
{
    private readonly IProcessExecutor _processExecutor;
    private readonly RustServerUpdateOptions _options;
    private readonly OxideUpdateOptions _oxideOptions;
    private readonly ReleaseApplyOptions _releaseOptions;
    private readonly IRustRuntimeApplier _rustApplier;
    private readonly IOxideRuntimeApplier _oxideApplier;

    public RustServerUpdater(
        IProcessExecutor processExecutor,
        RustServerUpdateOptions options,
        OxideUpdateOptions oxideOptions,
        ReleaseApplyOptions releaseOptions,
        IRustRuntimeApplier rustApplier,
        IOxideRuntimeApplier oxideApplier)
    {
        _processExecutor = processExecutor;
        _options = options;
        _oxideOptions = oxideOptions;
        _releaseOptions = releaseOptions;
        _rustApplier = rustApplier;
        _oxideApplier = oxideApplier;
    }

    public async Task<RustServerUpdateResult> UpdateAsync(CancellationToken cancellationToken = default)
    {
        ValidateConfiguration();
        cancellationToken.ThrowIfCancellationRequested();

        // Rust can overwrite Oxide-patched assemblies. Download both payloads before
        // touching Runtime so a failed Oxide download cannot uninstall existing Oxide.
        var managed = Path.Combine(_releaseOptions.RuntimeRoot, "RustDedicated_Data", "Managed");
        var oxideInstalled = Directory.Exists(managed) &&
            Directory.EnumerateFiles(managed, "Oxide.*.dll", SearchOption.TopDirectoryOnly).Any();

        using var rustStaging = new ManualUpdateStagingDirectory(_releaseOptions, "rust");
        var rustResult = await RunComposeAsync(
            _options.SteamCmdComposePath, "steamcmd", rustStaging.Path, cancellationToken);

        if (rustResult.ExitCode != 0)
        {
            return new RustServerUpdateResult(false, rustResult.ExitCode);
        }

        if (oxideInstalled)
        {
            if (string.IsNullOrWhiteSpace(_oxideOptions.OxideComposePath))
            {
                throw new OxideUpdateConfigurationException(
                    $"Configuration value '{OxideUpdateOptions.SectionName}:OxideComposePath' is required.");
            }

            using var oxideStaging = new ManualUpdateStagingDirectory(_releaseOptions, "oxide");
            var oxideResult = await RunComposeAsync(
                _oxideOptions.OxideComposePath, "oxide", oxideStaging.Path, cancellationToken);

            if (oxideResult.ExitCode != 0)
            {
                return new RustServerUpdateResult(false, oxideResult.ExitCode);
            }

            // Reject unsafe or empty Oxide payloads before starting a Rust replacement.
            OxideRuntimeApplier.ValidatePayload(oxideStaging.Path);
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                await _rustApplier.ApplyAsync(rustStaging.Path, cancellationToken);
            }
            finally
            {
                // Attempt to restore the existing Oxide patch even if Rust application
                // failed or was cancelled after it started changing Runtime.
                await _oxideApplier.ApplyAsync(oxideStaging.Path, CancellationToken.None);
            }
        }
        else
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _rustApplier.ApplyAsync(rustStaging.Path, cancellationToken);
        }

        return new RustServerUpdateResult(true, rustResult.ExitCode);
    }

    private Task<ProcessExecutionResult> RunComposeAsync(
        string composePath,
        string service,
        string stagingPath,
        CancellationToken cancellationToken)
    {
        return _processExecutor.ExecuteAsync(
            new ProcessExecutionRequest(
                "docker",
                ["compose", "-f", composePath, "run", "--rm", service],
                new Dictionary<string, string> { ["RUST_SERVER_PATH"] = stagingPath }),
            cancellationToken);
    }

    private void ValidateConfiguration()
    {
        if (string.IsNullOrWhiteSpace(_options.SteamCmdComposePath))
        {
            throw new RustServerUpdateConfigurationException(
                $"Configuration value '{RustServerUpdateOptions.SectionName}:SteamCmdComposePath' is required.");
        }
    }
}
