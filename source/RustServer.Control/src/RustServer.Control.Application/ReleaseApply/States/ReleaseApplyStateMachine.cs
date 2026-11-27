using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Application.ReleaseApply.States;

/// <summary>
/// State registry and guarded, persistable transitions. Concrete states own all execution
/// behavior and choose their next state; this class has no switch or storage dependencies.
/// </summary>
public sealed class ReleaseApplyStateMachine
{
    private readonly IReadOnlyDictionary<ReleaseApplyStage, IReleaseApplyState> _states;

    public ReleaseApplyStateMachine(IEnumerable<IReleaseApplyState> states)
    {
        ArgumentNullException.ThrowIfNull(states);
        var registered = states.ToArray();

        if (registered.Length != Enum.GetValues<ReleaseApplyStage>().Length ||
            registered.Select(s => s.Stage).Distinct().Count() != registered.Length)
        {
            throw new ArgumentException("Exactly one implementation for every Release Apply stage is required.", nameof(states));
        }

        _states = registered.ToDictionary(state => state.Stage);
    }

    public static ReleaseApplyStateMachine CreateDefault()
    {
        var states = new IReleaseApplyState[]
        {
            new SelectedState(),
            new DownloadedState(),
            new ExtractedState(),
            new RustAppliedState(),
            new OxideAppliedState(),
            new VerifiedState(),
            new CompletedState()
        };

        return new ReleaseApplyStateMachine(states);
    }

    public IReleaseApplyState Current(ReleaseApplySession snapshot)
    {
        return Resolve(snapshot.Stage);
    }

    private IReleaseApplyState Resolve(ReleaseApplyStage stage)
    {
        if (!_states.TryGetValue(stage, out var state))
        {
            throw new ReleaseApplyTransitionException(
                $"Persisted Release Apply state '{stage}' is not registered.");
        }

        return state;
    }

    public ReleaseApplySession Select(ReleasePackage release, Guid attemptId)
    {
        ArgumentNullException.ThrowIfNull(release);
        if (attemptId == Guid.Empty)
        {
            throw new ArgumentException("A nonempty attempt ID is required.", nameof(attemptId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(release.ReleaseId);
        ArgumentException.ThrowIfNullOrWhiteSpace(release.RustBuildId);
        ArgumentException.ThrowIfNullOrWhiteSpace(release.OxideVersion);
        ValidateArchive(release.RustArchive);
        ValidateArchive(release.OxideArchive);
        if (string.Equals(release.RustArchive.FileName, release.OxideArchive.FileName, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Rust and Oxide assets must be different.", nameof(release));
        }

        return new ReleaseApplySession(
            attemptId, release, ReleaseApplyStage.Selected,
            ReleaseApplyExecution.Ready, null, false);
    }

    public ReleaseApplySession Begin(ReleaseApplySession snapshot)
    {
        if (snapshot.Stage == ReleaseApplyStage.Completed)
        {
            throw new ReleaseApplyTransitionException("This Release Apply attempt is already completed.");
        }
        if (snapshot.Execution == ReleaseApplyExecution.Running)
        {
            throw new ReleaseApplyTransitionException(
                $"Release Apply attempt '{snapshot.Id}' is Running or interrupted. Use Reset Release to start again.");
        }
        if (snapshot.RequiresReconciliation)
        {
            throw new ReleaseApplyTransitionException(
                $"Release Apply attempt '{snapshot.Id}' may have partially modified Runtime. " +
                "Use Reset Release to select a new release and apply it from the beginning.");
        }

        _ = Current(snapshot);
        return snapshot with { Execution = ReleaseApplyExecution.Running, Error = null };
    }

    public ReleaseApplySession Complete(
        ReleaseApplySession running,
        IReleaseApplyState executedState,
        IReleaseApplyState nextState)
    {
        if (running.Execution != ReleaseApplyExecution.Running ||
            running.Stage != executedState.Stage ||
            running.Stage == ReleaseApplyStage.Completed)
        {
            throw new ReleaseApplyTransitionException("Completion does not match the active Release Apply state.");
        }

        // A state must return a registered concrete type, never just an arbitrary enum ID.
        var resolved = Resolve(nextState.Stage);
        if (resolved.GetType() != nextState.GetType() ||
            executedState.NextStateType != nextState.GetType() ||
            nextState.Stage == running.Stage)
        {
            throw new ReleaseApplyTransitionException(
                $"Release Apply state '{executedState.Stage}' returned invalid successor '{nextState.Stage}'.");
        }

        return running with
        {
            Stage = nextState.Stage,
            Execution = ReleaseApplyExecution.Ready,
            Error = null,
            RequiresReconciliation = false
        };
    }

    public ReleaseApplySession Fail(
        ReleaseApplySession running, IReleaseApplyState executedState, string error)
    {
        if (running.Execution != ReleaseApplyExecution.Running || running.Stage != executedState.Stage)
        {
            throw new ReleaseApplyTransitionException(
                $"Cannot record failure for stage '{executedState.Stage}' of attempt '{running.Id}'.");
        }

        var errorDetails = error;

        if (string.IsNullOrWhiteSpace(errorDetails))
        {
            errorDetails = $"Release Apply state '{executedState.Stage}' failed without a detailed error.";
        }

        return running with
        {
            Execution = ReleaseApplyExecution.Failed,
            Error = errorDetails,
            RequiresReconciliation = executedState.RequiresReconciliationOnFailure
        };
    }

    private static void ValidateArchive(ReleaseArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        if (string.IsNullOrWhiteSpace(archive.FileName) ||
            archive.FileName != Path.GetFileName(archive.FileName) ||
            archive.FileName.Contains('/') || archive.FileName.Contains((char)92) ||
            archive.SizeBytes <= 0 ||
            archive.Sha256.Length != 64 ||
            !archive.Sha256.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("Release must include safe archive asset names and valid SHA-256.");
        }
    }
}
