using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Application.ReleaseApply.States;

/// <summary>
/// Commit the installed pair and invalidate an in-progress Manual Update atomically.
/// Successful reapplication of the same published release must invalidate Manual Update too.
/// </summary>
public sealed class VerifiedState : IReleaseApplyState
{
    public ReleaseApplyStage Stage => ReleaseApplyStage.Verified;
    public Type? NextStateType => typeof(CompletedState);
    public bool RequiresReconciliationOnFailure => true;

    public async Task<IReleaseApplyState> ExecuteAsync(
        ReleaseApplyContext context, ReleaseApplySession session, CancellationToken cancellationToken = default)
    {
        await context.Committer.CommitAsync(session.Release, session.Id, cancellationToken);
        return new CompletedState();
    }
}
