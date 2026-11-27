using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Application.ReleaseApply.States;

/// <summary>Safely replace only clean Rust-owned paths in Runtime.</summary>
public sealed class ExtractedState : IReleaseApplyState
{
    public ReleaseApplyStage Stage => ReleaseApplyStage.Extracted;
    public Type? NextStateType => typeof(RustAppliedState);
    public bool RequiresReconciliationOnFailure => true;

    public Task ValidateAsync(
        ReleaseApplyContext context, ReleaseApplySession session, CancellationToken cancellationToken = default) =>
        context.EnsureServerStoppedAsync(cancellationToken);

    public async Task<IReleaseApplyState> ExecuteAsync(
        ReleaseApplyContext context, ReleaseApplySession session, CancellationToken cancellationToken = default)
    {
        var roots = await context.Workspace.GetRootsAsync(session.Id, cancellationToken);
        await context.RustApplier.ApplyAsync(roots.RustRoot, cancellationToken);
        return new RustAppliedState();
    }
}
