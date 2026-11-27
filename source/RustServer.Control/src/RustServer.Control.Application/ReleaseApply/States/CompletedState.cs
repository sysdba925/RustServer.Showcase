using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Application.ReleaseApply.States;

/// <summary>Terminal state: a new Select creates a new attempt, including for the same release.</summary>
public sealed class CompletedState : IReleaseApplyState
{
    public ReleaseApplyStage Stage => ReleaseApplyStage.Completed;
    public Type? NextStateType => null;
    public bool RequiresReconciliationOnFailure => false;

    public Task<IReleaseApplyState> ExecuteAsync(
        ReleaseApplyContext context, ReleaseApplySession session, CancellationToken cancellationToken = default) =>
        throw new ReleaseApplyTransitionException("This Release Apply attempt has already completed.");
}
