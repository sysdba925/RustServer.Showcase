using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Tests.ManualUpdate;

public sealed class ManualUpdateOperationStateMachineTests
{
    private readonly ManualUpdateOperationStateMachine _machine = new();
    private readonly Guid _workflowId = Guid.NewGuid();

    [Fact]
    public void QueueRequiresDistinctIdentitiesAndOperationSpecificParameters()
    {
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Queue(Guid.Empty, Guid.NewGuid(), ManualUpdateOperationType.CheckSource));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Queue(_workflowId, Guid.Empty, ManualUpdateOperationType.CheckSource));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Queue(_workflowId, Guid.NewGuid(), ManualUpdateOperationType.PrepareRust));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Queue(_workflowId, Guid.NewGuid(), ManualUpdateOperationType.PrepareRust,
                (ManualUpdatePreparationMode)99));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Queue(_workflowId, Guid.NewGuid(), ManualUpdateOperationType.ApplyOxide));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Queue(_workflowId, Guid.NewGuid(), ManualUpdateOperationType.CheckSource,
                oxideVersionId: "unexpected"));

        var queued = _machine.Queue(
            _workflowId, Guid.NewGuid(), ManualUpdateOperationType.PrepareRust,
            ManualUpdatePreparationMode.KeepCurrent);

        Assert.Equal(ManualUpdateOperationStatus.Queued, queued.Status);
        Assert.Null(queued.Step);
        Assert.Null(queued.Progress);
        Assert.Empty(queued.Logs);
    }

    [Fact]
    public void StepsMustFollowOwnTypedSequenceAndProgressCannotDecrease()
    {
        var op = _machine.Queue(_workflowId, Guid.NewGuid(), ManualUpdateOperationType.CheckSource);
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Advance(op, CheckSourceStep.ValidatingAppliedRelease, "validate"));

        op = _machine.Start(op);
        Assert.Throws<ManualUpdateTransitionException>(() => _machine.Start(op));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Advance(op, ApplyRustStep.ValidatingStoppedRuntime, "incorrect operation"));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Advance(op, CheckSourceStep.CheckingCleanArchive, "skipped validation"));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Complete(op, new CheckSourceResult("r", "b", "archive")));

        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.ReportProgress(op, "no step yet", 10));

        op = _machine.Advance(op, CheckSourceStep.ValidatingAppliedRelease, "checking", 30);
        op = _machine.ReportProgress(op, "still validating", 45);
        Assert.Equal(45, op.Progress);
        Assert.Equal("still validating", op.Description);
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.ReportProgress(op, "regression", 15));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Advance(op, CheckSourceStep.CheckingCleanArchive, "going backwards", 29));
        op = _machine.ReportProgress(op, "progress unknown", null);
        Assert.Null(op.Progress);
        op = _machine.AppendLog(op, "release loaded");
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Advance(op, CheckSourceStep.ValidatingAppliedRelease, "duplicate"));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Advance(op, CheckSourceStep.CheckingCleanArchive, "overflow", 101));
        op = _machine.Advance(op, CheckSourceStep.CheckingCleanArchive, "archive verified", 80);

        Assert.Equal("CheckingCleanArchive", op.Step);
        Assert.Equal(80, op.Progress);
        Assert.Equal(["release loaded"], op.Logs);

        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Complete(op, new ApplyRustResult("wrong kind")));
        op = _machine.Complete(op, new CheckSourceResult("release", "build", "archive"));
        Assert.Equal(ManualUpdateOperationStatus.Completed, op.Status);
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Fail(op, new ManualUpdateError("err", "late"), false));
    }

    [Theory]
    [InlineData(ManualUpdatePreparationMode.SteamCMD, PrepareRustStep.UpdatingWithSteamCMD)]
    [InlineData(ManualUpdatePreparationMode.KeepCurrent, PrepareRustStep.ReusingCurrentRust)]
    public void PrepareRustHasAnExclusiveModeSpecificPath(
        ManualUpdatePreparationMode mode, PrepareRustStep expectedStep)
    {
        var op = _machine.Start(_machine.Queue(_workflowId, Guid.NewGuid(),
            ManualUpdateOperationType.PrepareRust, mode));
        op = _machine.Advance(op, PrepareRustStep.Validating, "valid");
        op = _machine.Advance(op, PrepareRustStep.RestoringWorkspace, "restored");

        var forbidden = mode == ManualUpdatePreparationMode.SteamCMD
            ? PrepareRustStep.ReusingCurrentRust
            : PrepareRustStep.UpdatingWithSteamCMD;
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Advance(op, forbidden, "wrong branch"));

        op = _machine.Advance(op, expectedStep, "source prepared");
        op = _machine.Advance(op, PrepareRustStep.CreatingRustDraft, "archiving");
        op = _machine.Advance(op, PrepareRustStep.Verifying, "verified");

        op = _machine.Complete(op, new PrepareRustResult(
            mode, "build", "workspace", new ManualUpdateDraftArtifact("draft", new string('a', 64), 2)));
        Assert.Equal(ManualUpdateOperationStatus.Completed, op.Status);
    }

    [Fact]
    public void EveryOtherOperationHasItsOwnOrderedSteps()
    {
        var rust = _machine.Start(_machine.Queue(
            _workflowId, Guid.NewGuid(), ManualUpdateOperationType.ApplyRust));
        foreach (var step in Enum.GetValues<ApplyRustStep>())
        {
            rust = _machine.Advance(rust, step, step.ToString());
        }

        Assert.Equal(ManualUpdateOperationStatus.Completed,
            _machine.Complete(rust, new ApplyRustResult("build")).Status);

        var oxide = _machine.Start(_machine.Queue(
            _workflowId, Guid.NewGuid(), ManualUpdateOperationType.ApplyOxide, oxideVersionId: "oxide"));
        foreach (var step in Enum.GetValues<ApplyOxideStep>())
        {
            oxide = _machine.Advance(oxide, step, step.ToString());
        }

        Assert.Equal(ManualUpdateOperationStatus.Completed,
            _machine.Complete(oxide, new ApplyOxideResult("oxide",
                new ManualUpdateDraftArtifact("archive", new string('a', 64), 7))).Status);

        var publish = _machine.Start(_machine.Queue(
            _workflowId, Guid.NewGuid(), ManualUpdateOperationType.PublishRelease));
        foreach (var step in Enum.GetValues<PublishReleaseStep>())
        {
            publish = _machine.Advance(publish, step, step.ToString());
        }

        Assert.Equal(ManualUpdateOperationStatus.Completed,
            _machine.Complete(publish, new PublishReleaseResult("published")).Status);
    }

    [Fact]
    public void InterruptionAndFailureRequireExplicitReconciliation()
    {
        var op = _machine.Start(_machine.Queue(
            _workflowId, Guid.NewGuid(), ManualUpdateOperationType.ApplyRust));
        op = _machine.Advance(op, ApplyRustStep.ValidatingStoppedRuntime, "checking");

        var interrupted = _machine.InterruptAfterRestart(op);
        Assert.Equal(ManualUpdateOperationStatus.Interrupted, interrupted.Status);
        Assert.True(interrupted.RequiresReconciliation);
        Assert.Throws<ManualUpdateTransitionException>(() => _machine.Start(interrupted));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.ConfirmCompletedAfterReconciliation(interrupted, new PublishReleaseResult("wrong")));

        var safe = _machine.ConfirmSafeToRetry(interrupted);
        Assert.False(safe.RequiresReconciliation);
        Assert.Equal(ManualUpdateOperationStatus.Interrupted, safe.Status);
        Assert.Throws<ManualUpdateTransitionException>(() => _machine.ConfirmSafeToRetry(safe));

        var failed = _machine.Fail(_machine.Queue(
            _workflowId, Guid.NewGuid(), ManualUpdateOperationType.ApplyRust),
            new ManualUpdateError("unavailable", "server unavailable"), false);
        Assert.Equal(ManualUpdateOperationStatus.Failed, failed.Status);
        Assert.False(failed.RequiresReconciliation);
        Assert.Throws<ManualUpdateTransitionException>(() => _machine.ConfirmSafeToRetry(failed));
    }
}
