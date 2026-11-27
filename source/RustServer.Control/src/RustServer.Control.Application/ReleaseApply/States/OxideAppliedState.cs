using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Application.ReleaseApply.States;

/// <summary>Verify that both installed versions match the selected immutable pair.</summary>
public sealed class OxideAppliedState : IReleaseApplyState
{
    public ReleaseApplyStage Stage => ReleaseApplyStage.OxideApplied;
    public Type? NextStateType => typeof(VerifiedState);
    public bool RequiresReconciliationOnFailure => false;

    public async Task<IReleaseApplyState> ExecuteAsync(
        ReleaseApplyContext context, ReleaseApplySession session, CancellationToken cancellationToken = default)
    {
        await context.Verifier.VerifyAsync(session.Release, session.Id, cancellationToken);
        return new VerifiedState();
    }
}
