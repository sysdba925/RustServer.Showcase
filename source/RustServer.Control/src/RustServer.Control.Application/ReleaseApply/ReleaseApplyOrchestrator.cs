using RustServer.Control.Application.ReleaseApply.States;
using RustServer.Control.Application.Servers;
using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Application.ReleaseApply;

/// <summary>
/// Executes Release Apply states, guards concurrent mutations and durably records transitions.
/// Concrete states own their actions. The orchestrator never chooses an applier by stage.
/// </summary>
public sealed class ReleaseApplyOrchestrator
{
    private readonly ReleaseApplyStateMachine _machine;
    private readonly ReleaseApplyContext _context;
    private readonly IReleaseApplySessionStore _sessions;
    private readonly IServerMutationLock _mutationLock;

    public ReleaseApplyOrchestrator(
        ReleaseApplyStateMachine machine,
        ReleaseApplyContext context,
        IReleaseApplySessionStore sessions,
        IServerMutationLock mutationLock)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(mutationLock);

        _machine = machine;
        _context = context;
        _sessions = sessions;
        _mutationLock = mutationLock;
    }

    public Task<ReleaseApplySession?> GetStateAsync(
        CancellationToken cancellationToken = default)
    {
        return _sessions.LoadAsync(cancellationToken);
    }

    public Task<ReleaseApplySession> SelectAsync(
        string releaseId,
        bool replaceExisting = false,
        Guid? attemptId = null,
        CancellationToken cancellationToken = default)
    {
        return _mutationLock.ExecuteAsync(
            () => SelectCoreAsync(releaseId, replaceExisting, attemptId, cancellationToken),
            cancellationToken);
    }

    /// <summary>
    /// Returns the workflow to release selection without undoing any Runtime changes.
    /// The caller must serialize this with queued and executing Release Apply operations.
    /// </summary>
    public Task ResetAsync(CancellationToken cancellationToken = default)
    {
        return _mutationLock.ExecuteAsync(
            () => _sessions.ClearAsync(cancellationToken),
            cancellationToken);
    }

    public Task<ReleaseApplySession> AdvanceAsync(
        Guid attemptId,
        CancellationToken cancellationToken = default)
    {
        return _mutationLock.ExecuteAsync(
            () => AdvanceCoreAsync(attemptId, cancellationToken),
            cancellationToken);
    }

    public Task<ReleaseApplySession> ApplyAllAsync(
        Guid attemptId,
        CancellationToken cancellationToken = default)
    {
        return _mutationLock.ExecuteAsync(
            () => ApplyAllCoreAsync(attemptId, cancellationToken),
            cancellationToken);
    }

    private async Task<ReleaseApplySession> SelectCoreAsync(
        string releaseId,
        bool replaceExisting,
        Guid? attemptId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(releaseId);

        var current = await _sessions.LoadAsync(cancellationToken);

        if (current?.Execution == ReleaseApplyExecution.Running ||
            current?.RequiresReconciliation == true)
        {
            throw new ReleaseApplyTransitionException(
                $"Cannot select release '{releaseId}': existing attempt '{current?.Id}' " +
                $"is still running or was interrupted at stage '{current?.Stage}'. " +
                "Use Reset Release to return to release selection.");
        }

        if (current is { Stage: not ReleaseApplyStage.Completed } && !replaceExisting)
        {
            throw new ReleaseApplyTransitionException(
                $"Cannot select release '{releaseId}': unfinished attempt '{current.Id}' " +
                $"for release '{current.Release.ReleaseId}' must be explicitly replaced.");
        }

        var release = await _context.Remote.GetReleaseAsync(releaseId, cancellationToken);

        if (release is null ||
            !string.Equals(release.ReleaseId, releaseId, StringComparison.Ordinal))
        {
            throw new ReleaseApplyTransitionException(
                $"Remote Release provider returned an unexpected release for requested ID '{releaseId}'.");
        }

        var selectedAttemptId = Guid.NewGuid();

        if (attemptId.HasValue)
        {
            selectedAttemptId = attemptId.Value;
        }

        var selected = _machine.Select(release, selectedAttemptId);
        await _sessions.SaveAsync(selected, cancellationToken);

        return selected;
    }

    private async Task<ReleaseApplySession> ApplyAllCoreAsync(
        Guid attemptId,
        CancellationToken cancellationToken)
    {
        var snapshot = await RequireAttemptAsync(attemptId, cancellationToken);

        while (snapshot.Stage != ReleaseApplyStage.Completed)
        {
            snapshot = await AdvanceCoreAsync(attemptId, cancellationToken);

            if (snapshot.Execution == ReleaseApplyExecution.Failed)
            {
                break;
            }
        }

        return snapshot;
    }

    private async Task<ReleaseApplySession> AdvanceCoreAsync(
        Guid attemptId,
        CancellationToken cancellationToken)
    {
        var snapshot = await RequireAttemptAsync(attemptId, cancellationToken);
        var state = _machine.Current(snapshot);
        var running = _machine.Begin(snapshot);

        await state.ValidateAsync(_context, snapshot, cancellationToken);

        // Running is written before side effects. An interrupted step is never blindly replayed.
        await _sessions.SaveAsync(running, cancellationToken);

        IReleaseApplyState next;

        try
        {
            next = await state.ExecuteAsync(_context, running, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            var cancellationReason = $"Release Apply attempt '{attemptId}' was cancelled " +
                $"while executing state '{state.Stage}'. The actual Runtime state must be checked.";

            await PersistFailureAsync(running, state, cancellationReason, CancellationToken.None);
            throw;
        }
        catch (Exception exception)
        {
            var failureReason = $"Release Apply attempt '{attemptId}' failed " +
                $"while executing state '{state.Stage}': {exception.Message}";

            return await PersistFailureAsync(running, state, failureReason, CancellationToken.None);
        }

        // A failed success write leaves the durable snapshot Running for explicit reconciliation.
        var completed = _machine.Complete(running, state, next);
        await _sessions.SaveAsync(completed, cancellationToken);

        return completed;
    }

    private async Task<ReleaseApplySession> RequireAttemptAsync(
        Guid attemptId,
        CancellationToken cancellationToken)
    {
        var snapshot = await _sessions.LoadAsync(cancellationToken);

        if (snapshot is null || snapshot.Id != attemptId)
        {
            throw new ReleaseApplyTransitionException(
                $"Release Apply attempt '{attemptId}' is not current. " +
                $"Persisted attempt: '{snapshot?.Id}'.");
        }

        return snapshot;
    }

    private async Task<ReleaseApplySession> PersistFailureAsync(
        ReleaseApplySession running,
        IReleaseApplyState state,
        string error,
        CancellationToken cancellationToken)
    {
        var failed = _machine.Fail(running, state, error);
        await _sessions.SaveAsync(failed, cancellationToken);

        return failed;
    }
}
