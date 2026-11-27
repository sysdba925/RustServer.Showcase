using System.Text.Json;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Application.ManualUpdate.States;
using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Tests.ManualUpdate;

public sealed class ManualUpdateContextTests
{
    private readonly ManualUpdateWorkflowStateMachine _machine = new();

    [Fact]
    public void RestoreUsesCompletedStagesRatherThanUiNavigation()
    {
        var initial = _machine.Create(Guid.NewGuid()) with
        {
            CurrentStage = ManualUpdateStage.CreateRelease,
            CompletedStages = [ManualUpdateStage.Source, ManualUpdateStage.UpdateRust],
            Status = ManualUpdateWorkflowStatus.WaitingForOperator
        };

        var persisted = JsonSerializer.Serialize(initial);
        Assert.DoesNotContain("SourceState", persisted);
        Assert.DoesNotContain("ApplyRustState", persisted);
        var restored = JsonSerializer.Deserialize<ManualUpdateWorkflowSnapshot>(persisted)!;
        var context = new ManualUpdateContext(restored);
        Assert.IsType<ApplyRustState>(context.CurrentState);
        Assert.Equal(ManualUpdateStage.CreateRelease, context.Snapshot.CurrentStage);
        Assert.Throws<ManualUpdateTransitionException>(() => context.TransitionToNextState());

        var anotherTab = _machine.SelectStage(restored, ManualUpdateStage.Source);
        Assert.IsType<ApplyRustState>(new ManualUpdateContext(anotherTab).CurrentState);
    }

    [Fact]
    public void InvalidPersistedSequenceAndPrematureTerminalCompletionAreRejected()
    {
        var snapshot = _machine.Create(Guid.NewGuid());
        Assert.Throws<ManualUpdateTransitionException>(() =>
            new ManualUpdateContext(snapshot with { CompletedStages = [ManualUpdateStage.UpdateRust] }));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            new ManualUpdateContext(snapshot with { Status = ManualUpdateWorkflowStatus.Completed }));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            new ManualUpdateContext(snapshot with
            {
                CompletedStages = [ManualUpdateStage.Source, ManualUpdateStage.ApplyRust]
            }));
    }

    [Fact]
    public void TerminalStateCannotAdvanceAndCannotQueueOperations()
    {
        var snapshot = _machine.Create(Guid.NewGuid()) with
        {
            CompletedStages =
            [
                ManualUpdateStage.Source,
                ManualUpdateStage.UpdateRust,
                ManualUpdateStage.ApplyRust,
                ManualUpdateStage.Oxide,
                ManualUpdateStage.CreateRelease
            ],
            Status = ManualUpdateWorkflowStatus.Completed
        };
        var context = new ManualUpdateContext(snapshot);
        Assert.IsType<CreateReleaseState>(context.CurrentState);
        Assert.Null(context.CurrentState.NextState);
        Assert.Throws<ManualUpdateTransitionException>(() => context.TransitionToNextState());
        Assert.Throws<ManualUpdateTransitionException>(() =>
            context.EnsureCanQueue(ManualUpdateOperationType.PublishRelease, retry: false));
    }
}
