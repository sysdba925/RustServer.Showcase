using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Application.ReleaseApply.States;

/// <summary>Rebuild clean, separate Rust and Oxide workspaces from the cached archives.</summary>
public sealed class DownloadedState : IReleaseApplyState
{
    public ReleaseApplyStage Stage => ReleaseApplyStage.Downloaded;
    public Type? NextStateType => typeof(ExtractedState);
    public bool RequiresReconciliationOnFailure => false;

    public async Task<IReleaseApplyState> ExecuteAsync(
        ReleaseApplyContext context, ReleaseApplySession session, CancellationToken cancellationToken = default)
    {
        await context.Workspace.PrepareAsync(session.Id, session.Release, cancellationToken);
        return new ExtractedState();
    }
}
