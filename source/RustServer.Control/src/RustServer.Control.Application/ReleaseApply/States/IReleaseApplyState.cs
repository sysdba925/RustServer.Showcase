using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Application.ReleaseApply.States;

/// <summary>
/// Behavioral state. Each implementation owns exactly one operation and selects its successor.
/// The orchestrator never switches on stage to decide which port to invoke.
/// </summary>
public interface IReleaseApplyState
{
    /// <summary>Stable ID for persistence and UI, not the state implementation.</summary>
    ReleaseApplyStage Stage { get; }

    /// <summary>
    /// Indicates a failed execution may already have changed Runtime or installed-pair state;
    /// in that case automatic retry is forbidden until actual effects are reconciled.
    /// </summary>
    bool RequiresReconciliationOnFailure { get; }

    /// <summary>Allowed successor type, declared by this concrete state (null for terminal).</summary>
    Type? NextStateType { get; }

    /// <summary>Preconditions checked before persisting Running; failures do not mutate Runtime.</summary>
    Task ValidateAsync(
        ReleaseApplyContext context, ReleaseApplySession session, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    /// <summary>Performs this state's operation and returns the next concrete state on success.</summary>
    Task<IReleaseApplyState> ExecuteAsync(
        ReleaseApplyContext context,
        ReleaseApplySession session,
        CancellationToken cancellationToken = default);
}
