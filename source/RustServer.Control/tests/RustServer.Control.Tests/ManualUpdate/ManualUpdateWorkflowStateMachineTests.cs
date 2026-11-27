using System.Text.Json;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Application.ManualUpdate.States;
using RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Tests.ManualUpdate;

public sealed class ManualUpdateWorkflowStateMachineTests
{
    private const string Build = "rust-build-1";
    private const string UpdatedBuild = "rust-build-2";
    private const string Oxide = "oxide-2026";
    private const string AppliedRelease = "release-original";
    private static readonly ManualUpdateDraftArtifact RustDraft =
        new("draft/rust.zip", new string('a', 64), 1234);
    private static readonly ManualUpdateDraftArtifact OxideDraft =
        new("draft/oxide.zip", new string('b', 64), 5678);
    private readonly ManualUpdateWorkflowStateMachine _machine = new();

    [Theory]
    [InlineData(ManualUpdatePreparationMode.SteamCMD)]
    [InlineData(ManualUpdatePreparationMode.KeepCurrent)]
    public void FiveStagesCompleteInOrderWithoutAutomaticUiNavigation(ManualUpdatePreparationMode mode)
    {
        var initial = _machine.Create(Guid.NewGuid());
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.QueuePrepareRust(initial, Guid.NewGuid(), mode));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.QueueApplyRust(initial, Guid.NewGuid()));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.QueueApplyOxide(initial, Guid.NewGuid(), Oxide));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.QueuePublishRelease(initial, Guid.NewGuid()));

        var source = CompleteSource(initial);
        Assert.Equal(ManualUpdateWorkflowStatus.WaitingForOperator, source.Status);
        Assert.Equal(ManualUpdateStage.Source, source.CurrentStage);
        Assert.Equal([ManualUpdateStage.Source], source.CompletedStages);
        Assert.Equal(AppliedRelease, source.SourceRelease?.ReleaseId);
        Assert.IsType<UpdateRustState>(new ManualUpdateContext(source).CurrentState);

        var prepared = CompletePreparation(source, mode);
        Assert.Equal(ManualUpdateStage.Source, prepared.CurrentStage);
        Assert.Equal([ManualUpdateStage.Source, ManualUpdateStage.UpdateRust], prepared.CompletedStages);
        Assert.Equal(mode == ManualUpdatePreparationMode.KeepCurrent ? Build : UpdatedBuild,
            prepared.RustBuildId);
        Assert.Equal(RustDraft, prepared.Drafts.Rust);
        Assert.IsType<ApplyRustState>(new ManualUpdateContext(prepared).CurrentState);

        var applied = CompleteRust(prepared);
        Assert.IsType<OxideState>(new ManualUpdateContext(applied).CurrentState);
        var oxide = CompleteOxide(applied);
        Assert.IsType<CreateReleaseState>(new ManualUpdateContext(oxide).CurrentState);
        Assert.Equal(ManualUpdateWorkflowStatus.WaitingForOperator, oxide.Status);
        Assert.Equal(ManualUpdateStage.Source, oxide.CurrentStage);
        Assert.Equal(Oxide, oxide.OxideVersionId);
        Assert.Equal(OxideDraft, oxide.Drafts.Oxide);

        // Waiting for real operator testing is not an active operation.
        Assert.DoesNotContain(oxide.OperationHistory, operation =>
            operation.Status is ManualUpdateOperationStatus.Queued or ManualUpdateOperationStatus.Running);

        oxide = _machine.SelectStage(oxide, ManualUpdateStage.CreateRelease);
        var complete = CompletePublication(oxide);
        Assert.Equal(ManualUpdateWorkflowStatus.Completed, complete.Status);
        Assert.IsType<CreateReleaseState>(new ManualUpdateContext(complete).CurrentState);
        Assert.Equal(ManualUpdateStage.CreateRelease, complete.CurrentStage);
        Assert.Equal(5, complete.CompletedStages.Count);
        Assert.Equal(5, complete.OperationHistory.Count);
        Assert.All(complete.OperationHistory, operation =>
            Assert.Equal(ManualUpdateOperationStatus.Completed, operation.Status));
        Assert.Equal("new-release", complete.StageResults.PublishRelease?.ReleaseId);
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.QueueCheckSource(complete, Guid.NewGuid()));
    }

    [Fact]
    public void OnlyOneOperationMayBeActiveAndHistoryIdentitiesCannotBeReused()
    {
        var initial = _machine.Create(Guid.NewGuid());
        var operationId = Guid.NewGuid();
        var queued = _machine.QueueCheckSource(initial, operationId);

        Assert.Equal(ManualUpdateWorkflowStatus.RunningOperation, queued.Status);
        Assert.Equal(ManualUpdateOperationStatus.Queued, queued.OperationHistory.Single().Status);
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.QueueCheckSource(queued, Guid.NewGuid()));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.CompleteOperation(queued, operationId, new CheckSourceResult(
                AppliedRelease, Build, "archive")));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.StartOperation(queued, Guid.NewGuid()));

        var completed = CompleteSource(initial, operationId);
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.QueuePrepareRust(completed, operationId, ManualUpdatePreparationMode.KeepCurrent));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.QueueCheckSource(completed, Guid.NewGuid()));
    }

    [Fact]
    public void ResultGuardsRejectUnverifiedSourceWrongBuildAndInvalidDrafts()
    {
        var initial = _machine.Create(Guid.NewGuid());
        var sourceOp = Guid.NewGuid();
        var source = _machine.StartOperation(_machine.QueueCheckSource(initial, sourceOp), sourceOp);
        foreach (var step in Enum.GetValues<CheckSourceStep>())
        {
            source = _machine.AdvanceOperation(source, sourceOp, step, "check");
        }

        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.CompleteOperation(source, sourceOp,
                new CheckSourceResult(AppliedRelease, Build, "")));

        var validated = _machine.CompleteOperation(source, sourceOp,
            new CheckSourceResult(AppliedRelease, Build, "clean-archive"));

        var prepareId = Guid.NewGuid();
        var prepared = _machine.StartOperation(_machine.QueuePrepareRust(
            validated, prepareId, ManualUpdatePreparationMode.KeepCurrent), prepareId);
        foreach (var step in new[]
        {
            PrepareRustStep.Validating,
            PrepareRustStep.RestoringWorkspace,
            PrepareRustStep.ReusingCurrentRust,
            PrepareRustStep.CreatingRustDraft,
            PrepareRustStep.Verifying
        })
        {
            prepared = _machine.AdvanceOperation(prepared, prepareId, step, step.ToString());
        }

        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.CompleteOperation(prepared, prepareId,
                new PrepareRustResult(ManualUpdatePreparationMode.SteamCMD, UpdatedBuild, "workspace", RustDraft)));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.CompleteOperation(prepared, prepareId,
                new PrepareRustResult(ManualUpdatePreparationMode.KeepCurrent, UpdatedBuild,
                    "workspace", RustDraft)));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.CompleteOperation(prepared, prepareId,
                new PrepareRustResult(ManualUpdatePreparationMode.KeepCurrent, Build,
                    "workspace", RustDraft with { Sha256 = "invalid" })));

        prepared = _machine.CompleteOperation(prepared, prepareId,
            new PrepareRustResult(ManualUpdatePreparationMode.KeepCurrent, Build, "workspace", RustDraft));

        var applyId = Guid.NewGuid();
        var rust = _machine.StartOperation(_machine.QueueApplyRust(prepared, applyId), applyId);
        foreach (var step in Enum.GetValues<ApplyRustStep>())
        {
            rust = _machine.AdvanceOperation(rust, applyId, step, step.ToString());
        }

        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.CompleteOperation(rust, applyId, new ApplyRustResult("other-build")));

        rust = _machine.CompleteOperation(rust, applyId, new ApplyRustResult(Build));
        var oxideId = Guid.NewGuid();
        var oxide = _machine.StartOperation(_machine.QueueApplyOxide(rust, oxideId, Oxide), oxideId);
        foreach (var step in Enum.GetValues<ApplyOxideStep>())
        {
            oxide = _machine.AdvanceOperation(oxide, oxideId, step, step.ToString());
        }

        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.CompleteOperation(oxide, oxideId, new ApplyOxideResult("other-version", OxideDraft)));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.CompleteOperation(oxide, oxideId,
                new ApplyOxideResult(Oxide, OxideDraft with { SizeBytes = 0 })));
    }

    [Fact]
    public void FailedApplyRustRequiringReconciliationIsNotResetOrReplayedOnRestart()
    {
        var prepared = CompletePreparation(
            CompleteSource(_machine.Create(Guid.NewGuid())), ManualUpdatePreparationMode.SteamCMD);
        var id = Guid.NewGuid();
        var running = _machine.StartOperation(_machine.QueueApplyRust(prepared, id), id);
        running = _machine.AdvanceOperation(running, id,
            ApplyRustStep.ValidatingStoppedRuntime, "stopped");
        running = _machine.AdvanceOperation(running, id,
            ApplyRustStep.ApplyingWorkspaceToRuntime, "partial Runtime copy may have happened");

        var failed = _machine.FailOperation(running, id,
            new ManualUpdateError("RustRuntimeApplyFailed", "Runtime contents require inspection"), true);

        Assert.Equal(ManualUpdateWorkflowStatus.Failed, failed.Status);
        Assert.Equal(ManualUpdateOperationStatus.Failed, failed.OperationHistory[^1].Status);
        Assert.True(failed.OperationHistory[^1].RequiresReconciliation);
        Assert.Equal([ManualUpdateStage.Source, ManualUpdateStage.UpdateRust], failed.CompletedStages);
        Assert.Null(failed.StageResults.ApplyRust);
        Assert.Equal(RustDraft, failed.Drafts.Rust);

        // A previously failed ApplyRust must survive service restart unchanged.
        var recovered = _machine.RecoverAfterRestart(failed);
        Assert.Same(failed, recovered);
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Retry(recovered, id, Guid.NewGuid()));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.QueueApplyRust(recovered, Guid.NewGuid()));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.QueueApplyOxide(recovered, Guid.NewGuid(), Oxide));

        // Even the explicit reconciliation transition refuses an unverified
        // build; only a separate operator-controlled verifier can decide.
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.ConfirmCompletedAfterReconciliation(
                recovered, id, new ApplyRustResult("unexpected-build")));
        Assert.Equal(ManualUpdateWorkflowStatus.Failed, recovered.Status);
        Assert.True(recovered.OperationHistory[^1].RequiresReconciliation);
    }

    [Fact]
    public void FailureAndRestartPreserveCompletedStagesAndRequireOperatorControlledRetry()
    {
        var source = CompleteSource(_machine.Create(Guid.NewGuid()));
        var prepared = CompletePreparation(source, ManualUpdatePreparationMode.KeepCurrent);
        var firstId = Guid.NewGuid();
        var queued = _machine.QueueApplyRust(prepared, firstId);
        var running = _machine.StartOperation(queued, firstId);
        running = _machine.AdvanceOperation(running, firstId,
            ApplyRustStep.ValidatingStoppedRuntime, "server is stopped");
        running = _machine.ReportOperationProgress(running, firstId, "validation complete", 15);
        running = _machine.AppendOperationLog(running, firstId, "validated stopped state");

        var interrupted = _machine.RecoverAfterRestart(running);
        Assert.Equal(ManualUpdateWorkflowStatus.Interrupted, interrupted.Status);
        Assert.Equal(ManualUpdateOperationStatus.Interrupted, interrupted.OperationHistory[^1].Status);
        Assert.True(interrupted.OperationHistory[^1].RequiresReconciliation);
        Assert.Equal([ManualUpdateStage.Source, ManualUpdateStage.UpdateRust], interrupted.CompletedStages);
        Assert.Equal(RustDraft, interrupted.Drafts.Rust);
        Assert.Equal(["validated stopped state"], interrupted.OperationHistory[^1].Logs);
        Assert.Equal(interrupted, _machine.RecoverAfterRestart(interrupted));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Retry(interrupted, firstId, Guid.NewGuid()));
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.QueueApplyOxide(interrupted, Guid.NewGuid(), Oxide));

        var safe = _machine.ConfirmSafeToRetry(interrupted, firstId);
        Assert.Equal(ManualUpdateWorkflowStatus.WaitingForOperator, safe.Status);
        var retryId = Guid.NewGuid();
        var retried = _machine.Retry(safe, firstId, retryId);
        Assert.Equal(ManualUpdateWorkflowStatus.RunningOperation, retried.Status);
        Assert.Equal(ManualUpdateOperationStatus.Interrupted, retried.OperationHistory[^2].Status);
        Assert.Equal(ManualUpdateOperationStatus.Queued, retried.OperationHistory[^1].Status);
        Assert.NotEqual(firstId, retryId);
        Assert.Equal(RustDraft, retried.Drafts.Rust);
        Assert.Throws<ManualUpdateTransitionException>(() => _machine.Retry(safe, firstId, firstId));
    }

    [Fact]
    public void ReconciliationMayConfirmVerifiedOutcomeButNeverAssumesSuccess()
    {
        var prepared = CompletePreparation(
            CompleteSource(_machine.Create(Guid.NewGuid())), ManualUpdatePreparationMode.SteamCMD);
        var id = Guid.NewGuid();
        var running = _machine.StartOperation(_machine.QueueApplyRust(prepared, id), id);
        running = _machine.AdvanceOperation(running, id,
            ApplyRustStep.ValidatingStoppedRuntime, "stopped");

        var interrupted = _machine.RecoverAfterRestart(running);
        Assert.DoesNotContain(ManualUpdateStage.ApplyRust, interrupted.CompletedStages);
        Assert.Null(interrupted.StageResults.ApplyRust);
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.ConfirmCompletedAfterReconciliation(interrupted, id,
                new ApplyRustResult("unverified-build")));

        var confirmed = _machine.ConfirmCompletedAfterReconciliation(
            interrupted, id, new ApplyRustResult(UpdatedBuild));
        Assert.Equal(ManualUpdateOperationStatus.Completed, confirmed.OperationHistory[^1].Status);
        Assert.Equal(ManualUpdateWorkflowStatus.WaitingForOperator, confirmed.Status);
        Assert.Contains(ManualUpdateStage.ApplyRust, confirmed.CompletedStages);
        Assert.Null(confirmed.LastError);
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.ConfirmCompletedAfterReconciliation(confirmed, id, new ApplyRustResult(UpdatedBuild)));
    }

    [Fact]
    public void FailedPublicationRetainsDraftsAndCannotAutomaticallyRestart()
    {
        var ready = CompleteOxide(CompleteRust(CompletePreparation(
            CompleteSource(_machine.Create(Guid.NewGuid())), ManualUpdatePreparationMode.KeepCurrent)));
        var id = Guid.NewGuid();
        var running = _machine.StartOperation(_machine.QueuePublishRelease(ready, id), id);
        running = _machine.AdvanceOperation(running, id,
            PublishReleaseStep.ValidatingPairAndDrafts, "ready");

        var failed = _machine.FailOperation(running, id,
            new ManualUpdateError("RemoteFailure", "GitHub response is unknown"), true);

        Assert.Equal(ManualUpdateWorkflowStatus.Failed, failed.Status);
        Assert.Equal("RemoteFailure", failed.LastError?.Code);
        Assert.Equal(RustDraft, failed.Drafts.Rust);
        Assert.Equal(OxideDraft, failed.Drafts.Oxide);
        Assert.Equal(4, failed.CompletedStages.Count);
        Assert.Null(failed.StageResults.PublishRelease);
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.Retry(failed, id, Guid.NewGuid()));

        var safe = _machine.ConfirmSafeToRetry(failed, id);
        var retry = _machine.Retry(safe, id, Guid.NewGuid());
        Assert.Equal(ManualUpdateOperationType.PublishRelease, retry.OperationHistory[^1].Type);
        Assert.Equal(RustDraft, retry.Drafts.Rust);
        Assert.Equal(OxideDraft, retry.Drafts.Oxide);
    }

    [Fact]
    public void KeepCurrentCanConfirmAlreadyInstalledRustWithoutAFileApplyOperation()
    {
        var source = CompleteSource(_machine.Create(Guid.NewGuid()));
        var prepared = CompletePreparation(source, ManualUpdatePreparationMode.KeepCurrent);
        var originalHistory = prepared.OperationHistory.Count;

        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.ConfirmVerifiedReusedRust(prepared, UpdatedBuild));

        var reuse = _machine.ConfirmVerifiedReusedRust(prepared, Build);
        Assert.Contains(ManualUpdateStage.ApplyRust, reuse.CompletedStages);
        Assert.True(reuse.StageResults.ApplyRust?.ReusedExistingRuntime);
        Assert.Equal(originalHistory, reuse.OperationHistory.Count);
        Assert.Equal(ManualUpdateWorkflowStatus.WaitingForOperator, reuse.Status);
        Assert.IsType<OxideState>(new ManualUpdateContext(reuse).CurrentState);
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.ConfirmVerifiedReusedRust(reuse, Build));

        var steam = CompletePreparation(source, ManualUpdatePreparationMode.SteamCMD);
        Assert.Throws<ManualUpdateTransitionException>(() =>
            _machine.ConfirmVerifiedReusedRust(steam, UpdatedBuild));
    }

    [Fact]
    public void SnapshotRoundTripsWithPolymorphicHistoryAndNoApiDependency()
    {
        var full = CompletePublication(CompleteOxide(CompleteRust(CompletePreparation(
            CompleteSource(_machine.Create(Guid.NewGuid())), ManualUpdatePreparationMode.KeepCurrent))));

        var json = JsonSerializer.Serialize(full);
        var restored = JsonSerializer.Deserialize<ManualUpdateWorkflowSnapshot>(json);

        Assert.NotNull(restored);
        Assert.Equal(full.WorkflowId, restored.WorkflowId);
        Assert.Equal(full.Status, restored.Status);
        Assert.Equal(full.CompletedStages, restored.CompletedStages);
        Assert.Equal(full.SourceRelease, restored.SourceRelease);
        Assert.Equal(full.Drafts.Rust, restored.Drafts.Rust);
        Assert.Equal(full.Drafts.Oxide, restored.Drafts.Oxide);
        Assert.Equal(5, restored.OperationHistory.Count);
        Assert.IsType<CheckSourceResult>(restored.OperationHistory[0].Result);
        Assert.IsType<PrepareRustResult>(restored.OperationHistory[1].Result);
        Assert.IsType<ApplyRustResult>(restored.OperationHistory[2].Result);
        Assert.IsType<ApplyOxideResult>(restored.OperationHistory[3].Result);
        Assert.IsType<PublishReleaseResult>(restored.OperationHistory[4].Result);
        Assert.Equal(full.StageResults.PublishRelease, restored.StageResults.PublishRelease);
    }

    private ManualUpdateWorkflowSnapshot CompleteSource(ManualUpdateWorkflowSnapshot snapshot, Guid? id = null)
    {
        var operationId = id ?? Guid.NewGuid();
        snapshot = _machine.StartOperation(_machine.QueueCheckSource(snapshot, operationId), operationId);
        foreach (var step in Enum.GetValues<CheckSourceStep>())
        {
            snapshot = _machine.AdvanceOperation(snapshot, operationId, step, step.ToString());
        }

        return _machine.CompleteOperation(snapshot, operationId,
            new CheckSourceResult(AppliedRelease, Build, "source/clean-rust.zip"));
    }

    private ManualUpdateWorkflowSnapshot CompletePreparation(
        ManualUpdateWorkflowSnapshot snapshot, ManualUpdatePreparationMode mode)
    {
        var id = Guid.NewGuid();
        snapshot = _machine.StartOperation(_machine.QueuePrepareRust(snapshot, id, mode), id);
        var specific = mode == ManualUpdatePreparationMode.SteamCMD
            ? PrepareRustStep.UpdatingWithSteamCMD : PrepareRustStep.ReusingCurrentRust;
        foreach (var step in new[]
        {
            PrepareRustStep.Validating, PrepareRustStep.RestoringWorkspace,
            specific, PrepareRustStep.CreatingRustDraft, PrepareRustStep.Verifying
        })
        {
            snapshot = _machine.AdvanceOperation(snapshot, id, step, step.ToString());
        }

        var rustBuildId = mode == ManualUpdatePreparationMode.KeepCurrent ? Build : UpdatedBuild;
        return _machine.CompleteOperation(snapshot, id,
            new PrepareRustResult(mode, rustBuildId, "workspace/rust", RustDraft));
    }

    private ManualUpdateWorkflowSnapshot CompleteRust(ManualUpdateWorkflowSnapshot snapshot)
    {
        var id = Guid.NewGuid();
        snapshot = _machine.StartOperation(_machine.QueueApplyRust(snapshot, id), id);
        foreach (var step in Enum.GetValues<ApplyRustStep>())
        {
            snapshot = _machine.AdvanceOperation(snapshot, id, step, step.ToString());
        }

        return _machine.CompleteOperation(snapshot, id, new ApplyRustResult(snapshot.RustBuildId!));
    }

    private ManualUpdateWorkflowSnapshot CompleteOxide(ManualUpdateWorkflowSnapshot snapshot)
    {
        var id = Guid.NewGuid();
        snapshot = _machine.StartOperation(_machine.QueueApplyOxide(snapshot, id, Oxide), id);
        foreach (var step in Enum.GetValues<ApplyOxideStep>())
        {
            snapshot = _machine.AdvanceOperation(snapshot, id, step, step.ToString());
        }

        return _machine.CompleteOperation(snapshot, id, new ApplyOxideResult(Oxide, OxideDraft));
    }

    private ManualUpdateWorkflowSnapshot CompletePublication(ManualUpdateWorkflowSnapshot snapshot)
    {
        var id = Guid.NewGuid();
        snapshot = _machine.StartOperation(_machine.QueuePublishRelease(snapshot, id), id);
        foreach (var step in Enum.GetValues<PublishReleaseStep>())
        {
            snapshot = _machine.AdvanceOperation(snapshot, id, step, step.ToString());
        }

        return _machine.CompleteOperation(snapshot, id, new PublishReleaseResult("new-release"));
    }
}
