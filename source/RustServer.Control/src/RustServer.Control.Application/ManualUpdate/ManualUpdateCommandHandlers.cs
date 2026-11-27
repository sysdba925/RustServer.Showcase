using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Application.ManualUpdate;

/// <summary>CheckSource inspects only the currently applied published Release.</summary>
public sealed class CheckSourceCommandHandler(ManualUpdateOrchestrator orchestrator)
{
    public Task<ManualUpdateSubmission> HandleAsync(CancellationToken cancellationToken = default) =>
        orchestrator.SubmitAsync(ManualUpdateOperationType.CheckSource,
            cancellationToken: cancellationToken);
}

/// <summary>Preparation is separate from applying files to Runtime.</summary>
public sealed class PrepareRustCommandHandler(ManualUpdateOrchestrator orchestrator)
{
    public Task<ManualUpdateSubmission> HandleAsync(
        ManualUpdatePreparationMode mode, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode), "Invalid Rust preparation mode.");
        }

        return orchestrator.SubmitAsync(ManualUpdateOperationType.PrepareRust,
            mode: mode, cancellationToken: cancellationToken);
    }
}

public sealed class ApplyRustCommandHandler(ManualUpdateOrchestrator orchestrator)
{
    public Task<ManualUpdateSubmission> HandleAsync(CancellationToken cancellationToken = default) =>
        orchestrator.SubmitAsync(ManualUpdateOperationType.ApplyRust,
            cancellationToken: cancellationToken);
}

public sealed class ApplyOxideCommandHandler(ManualUpdateOrchestrator orchestrator)
{
    public Task<ManualUpdateSubmission> HandleAsync(
        string oxideVersionId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(oxideVersionId);

        return orchestrator.SubmitAsync(ManualUpdateOperationType.ApplyOxide,
            oxideVersionId: oxideVersionId, cancellationToken: cancellationToken);
    }
}

public sealed class PublishReleaseCommandHandler(ManualUpdateOrchestrator orchestrator)
{
    public Task<ManualUpdateSubmission> HandleAsync(CancellationToken cancellationToken = default) =>
        orchestrator.SubmitAsync(ManualUpdateOperationType.PublishRelease,
            cancellationToken: cancellationToken);
}
