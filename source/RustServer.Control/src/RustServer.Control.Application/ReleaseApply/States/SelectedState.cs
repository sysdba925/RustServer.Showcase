using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Application.ReleaseApply.States;

/// <summary>Obtain both published assets as a verified pair, reusing valid local cache.</summary>
public sealed class SelectedState : IReleaseApplyState
{
    public ReleaseApplyStage Stage => ReleaseApplyStage.Selected;
    public Type? NextStateType => typeof(DownloadedState);
    public bool RequiresReconciliationOnFailure => false;

    public async Task<IReleaseApplyState> ExecuteAsync(
        ReleaseApplyContext context, ReleaseApplySession session, CancellationToken cancellationToken = default)
    {
        await context.Cache.EnsureCachedAsync(session.Release, context.Remote, cancellationToken);
        return new DownloadedState();
    }
}
