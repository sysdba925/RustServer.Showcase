using RustServer.Control.Application.ReleaseApply.States;
using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Tests;

public sealed class ReleaseApplyStateMachineTests
{
    private static readonly string Hash = new('a', 64);

    private static ReleasePackage Package => new(
        "release-1", "26139947", "2.0.7839",
        new ReleaseArchive("rust.zip", Hash, 100),
        new ReleaseArchive("oxide.zip", Hash, 200));

    [Fact]
    public void DefaultMachine_UsesConcreteBehavioralStates()
    {
        var machine = ReleaseApplyStateMachine.CreateDefault();
        var selected = machine.Select(Package, Guid.NewGuid());

        Assert.IsType<SelectedState>(machine.Current(selected));
        Assert.Equal(typeof(DownloadedState), machine.Current(selected).NextStateType);
        Assert.Equal(ReleaseApplyExecution.Ready, selected.Execution);
    }

    [Fact]
    public void ConcreteStatesDeclareAnUnbrokenTransitionChain()
    {
        var machine = ReleaseApplyStateMachine.CreateDefault();
        IReleaseApplyState[] order =
        [
            new SelectedState(),
            new DownloadedState(),
            new ExtractedState(),
            new RustAppliedState(),
            new OxideAppliedState(),
            new VerifiedState(),
            new CompletedState()
        ];

        for (var i = 0; i < order.Length - 1; i++)
        {
            Assert.Equal(order[i + 1].GetType(), order[i].NextStateType);
            Assert.Equal(order[i].GetType(), machine.Current(
                new ReleaseApplySession(Guid.NewGuid(), Package, order[i].Stage,
                    ReleaseApplyExecution.Ready, null, false)).GetType());
        }

        Assert.Null(order[^1].NextStateType);
    }

    [Fact]
    public void WrongSuccessorOrWrongExecutionCannotAdvance()
    {
        var machine = ReleaseApplyStateMachine.CreateDefault();
        var selected = machine.Select(Package, Guid.NewGuid());
        var state = machine.Current(selected);

        Assert.Throws<ReleaseApplyTransitionException>(() =>
            machine.Complete(selected, state, new DownloadedState()));

        var running = machine.Begin(selected);
        Assert.Throws<ReleaseApplyTransitionException>(() =>
            machine.Complete(running, state, new ExtractedState()));

        var completed = machine.Complete(running, state, new DownloadedState());
        Assert.Equal(ReleaseApplyStage.Downloaded, completed.Stage);
        Assert.Equal(ReleaseApplyExecution.Ready, completed.Execution);
        Assert.Null(completed.Error);
    }

    [Fact]
    public void FailedRustCopy_RequiresReconciliationBeforeNextExecution()
    {
        var machine = ReleaseApplyStateMachine.CreateDefault();
        var snapshot = new ReleaseApplySession(
            Guid.NewGuid(), Package, ReleaseApplyStage.Extracted,
            ReleaseApplyExecution.Ready, null, false);
        var state = machine.Current(snapshot);

        var failed = machine.Fail(machine.Begin(snapshot), state, "copy interrupted");

        Assert.Equal(ReleaseApplyStage.Extracted, failed.Stage);
        Assert.Equal(ReleaseApplyExecution.Failed, failed.Execution);
        Assert.True(failed.RequiresReconciliation);
        Assert.Throws<ReleaseApplyTransitionException>(() => machine.Begin(failed));
    }

    [Fact]
    public void FailedDownload_CanRetryWithoutLosingSelectedRelease()
    {
        var machine = ReleaseApplyStateMachine.CreateDefault();
        var selected = machine.Select(Package, Guid.NewGuid());
        var failed = machine.Fail(machine.Begin(selected), machine.Current(selected), "network unavailable");

        Assert.False(failed.RequiresReconciliation);
        Assert.Equal(ReleaseApplyStage.Selected, failed.Stage);
        Assert.Equal(ReleaseApplyExecution.Running, machine.Begin(failed).Execution);
    }

    [Fact]
    public void PersistedRunningAndCompletedAttemptsCannotBeginAgain()
    {
        var machine = ReleaseApplyStateMachine.CreateDefault();
        var selected = machine.Select(Package, Guid.NewGuid());
        Assert.Throws<ReleaseApplyTransitionException>(() => machine.Begin(machine.Begin(selected)));
        Assert.Throws<ReleaseApplyTransitionException>(() => machine.Begin(
            selected with { Stage = ReleaseApplyStage.Completed }));
    }

    [Fact]
    public void PublishedPairMustContainBothArchivesAndValidSha256()
    {
        var machine = ReleaseApplyStateMachine.CreateDefault();

        Assert.Throws<ArgumentException>(() =>
            machine.Select(Package with { RustArchive = new ReleaseArchive("oxide.zip", Hash, 1) }, Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() =>
            machine.Select(Package with { OxideArchive = new ReleaseArchive("oxide.zip", "bad", 1) }, Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => machine.Select(Package, Guid.Empty));
    }

    [Fact]
    public void AllStagesMustHaveOneRegisteredBehavioralImplementation()
    {
        Assert.Throws<ArgumentException>(() => new ReleaseApplyStateMachine(
            [new SelectedState(), new SelectedState()]));
    }
}
