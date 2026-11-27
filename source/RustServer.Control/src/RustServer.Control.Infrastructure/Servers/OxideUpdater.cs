using RustServer.Control.Application.Processes;
using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Application.Servers;
using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Infrastructure.Servers;

public sealed class OxideUpdater : IOxideUpdater
{
    private readonly IProcessExecutor _processExecutor;
    private readonly OxideUpdateOptions _options;
    private readonly ReleaseApplyOptions _releaseOptions;
    private readonly IOxideRuntimeApplier _applier;

    public OxideUpdater(
        IProcessExecutor processExecutor,
        OxideUpdateOptions options,
        ReleaseApplyOptions releaseOptions,
        IOxideRuntimeApplier applier)
    {
        _processExecutor = processExecutor;
        _options = options;
        _releaseOptions = releaseOptions;
        _applier = applier;
    }

    public async Task<OxideUpdateResult> UpdateAsync(CancellationToken cancellationToken = default)
    {
        ValidateConfiguration();
        cancellationToken.ThrowIfCancellationRequested();

        using var staging = new ManualUpdateStagingDirectory(_releaseOptions, "oxide");

        var executionResult = await _processExecutor.ExecuteAsync(
            new ProcessExecutionRequest(
                "docker",
                ["compose", "-f", _options.OxideComposePath, "run", "--rm", "oxide"],
                new Dictionary<string, string> { ["RUST_SERVER_PATH"] = staging.Path }),
            cancellationToken);

        if (executionResult.ExitCode == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _applier.ApplyAsync(staging.Path, cancellationToken);
        }

        return new OxideUpdateResult(executionResult.ExitCode == 0, executionResult.ExitCode);
    }

    private void ValidateConfiguration()
    {
        if (string.IsNullOrWhiteSpace(_options.OxideComposePath))
        {
            throw new OxideUpdateConfigurationException(
                $"Configuration value '{OxideUpdateOptions.SectionName}:OxideComposePath' is required.");
        }
    }
}
