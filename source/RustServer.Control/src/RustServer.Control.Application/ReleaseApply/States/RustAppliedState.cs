using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Application.ReleaseApply.States;

/// <summary>Overlay the Oxide archive paired with the installed Rust release.</summary>
public sealed class RustAppliedState : IReleaseApplyState
{
    public ReleaseApplyStage Stage => ReleaseApplyStage.RustApplied;
    public Type? NextStateType => typeof(OxideAppliedState);
    public bool RequiresReconciliationOnFailure => true;

    public Task ValidateAsync(
        ReleaseApplyContext context, ReleaseApplySession session, CancellationToken cancellationToken = default) =>
        context.EnsureServerStoppedAsync(cancellationToken);

    public async Task<IReleaseApplyState> ExecuteAsync(
        ReleaseApplyContext context, ReleaseApplySession session, CancellationToken cancellationToken = default)
    {
        var roots = await context.Workspace.GetRootsAsync(session.Id, cancellationToken);
        await context.OxideApplier.ApplyAsync(roots.OxideRoot, cancellationToken);
        return new OxideAppliedState();
    }
}
