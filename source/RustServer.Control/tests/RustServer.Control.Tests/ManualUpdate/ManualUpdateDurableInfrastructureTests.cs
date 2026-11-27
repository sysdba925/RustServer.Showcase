using System.Text.Json;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Domain.ManualUpdate;
using RustServer.Control.Infrastructure.ManualUpdate;
using RustServer.Control.Infrastructure.ReleaseApply;
using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Tests.ManualUpdate;

public sealed class ManualUpdateDurableInfrastructureTests
{
    [Fact]
    public async Task FirstReadCreatesStableDurableWorkflowAndRestartRetainsIt()
    {
        using var root = new StateRoot();
        var machine = new ManualUpdateWorkflowStateMachine();
        var store = root.Store(machine);

        var initial = await store.LoadAsync();
        var reopened = await root.Store(machine).LoadAsync();

        Assert.Equal(initial.WorkflowId, reopened.WorkflowId);
        Assert.Equal(ManualUpdateWorkflowStatus.Idle, reopened.Status);
        Assert.Empty(reopened.OperationHistory);
        Assert.True(File.Exists(root.WorkflowPath));
    }

    [Fact]
    public async Task WorkflowHistoryStepsLogsResultsAndDraftsSurviveStoreRestart()
    {
        using var root = new StateRoot();
        var machine = new ManualUpdateWorkflowStateMachine();
        var store = root.Store(machine);
        var operationId = Guid.NewGuid();

        await store.ChangeAsync(snapshot => machine.QueueCheckSource(snapshot, operationId));
        await store.ChangeAsync(snapshot => machine.StartOperation(snapshot, operationId));
        await store.ChangeAsync(snapshot => machine.AdvanceOperation(
            snapshot, operationId, CheckSourceStep.ValidatingAppliedRelease, "source", 20));
        await store.ChangeAsync(snapshot => machine.AppendOperationLog(snapshot, operationId, "reading"));
        await store.ChangeAsync(snapshot => machine.AdvanceOperation(
            snapshot, operationId, CheckSourceStep.CheckingCleanArchive, "archive", 90));
        await store.ChangeAsync(snapshot => machine.CompleteOperation(snapshot, operationId,
            new CheckSourceResult("installed", "build", "archive-ref")));

        var reopened = await root.Store(machine).LoadAsync();
        Assert.Equal(ManualUpdateWorkflowStatus.WaitingForOperator, reopened.Status);
        Assert.Equal("installed", reopened.SourceRelease?.ReleaseId);
        Assert.Equal([ManualUpdateStage.Source], reopened.CompletedStages);
        Assert.Single(reopened.OperationHistory);
        Assert.Equal("CheckingCleanArchive", reopened.OperationHistory[0].Step);
        Assert.Equal(90, reopened.OperationHistory[0].Progress);
        Assert.Equal(["reading"], reopened.OperationHistory[0].Logs);
        Assert.IsType<CheckSourceResult>(reopened.OperationHistory[0].Result);
        Assert.Equal(operationId, (await root.Store(machine).FindOperationAsync(operationId))?.OperationId);
    }

    [Fact]
    public async Task ConcurrentWritersAcrossStoreInstancesCannotCreateTwoActiveOperations()
    {
        using var root = new StateRoot();
        var machine = new ManualUpdateWorkflowStateMachine();
        var one = root.Store(machine);
        var two = root.Store(machine);
        await one.LoadAsync();

        var actions = Enumerable.Range(0, 12).Select(async number =>
        {
            var store = number % 2 == 0 ? one : two;
            try
            {
                await store.ChangeAsync(snapshot => machine.QueueCheckSource(snapshot, Guid.NewGuid()));
                return true;
            }
            catch (ManualUpdateTransitionException)
            {
                return false;
            }
        });

        var results = await Task.WhenAll(actions);
        Assert.Single(results, success => success);

        var reopened = await root.Store(machine).LoadAsync();
        Assert.Single(reopened.OperationHistory);
        Assert.Equal(ManualUpdateOperationStatus.Queued, reopened.OperationHistory[0].Status);
    }

    [Fact]
    public async Task CorruptedSnapshotAndInstalledEpochNeverResetSilently()
    {
        using var root = new StateRoot();
        var store = root.Store(new ManualUpdateWorkflowStateMachine());
        await store.LoadAsync();

        File.WriteAllText(root.WorkflowPath, "{broken");
        await Assert.ThrowsAsync<InvalidDataException>(() => root.Store(
            new ManualUpdateWorkflowStateMachine()).LoadAsync());
        Assert.Equal("{broken", File.ReadAllText(root.WorkflowPath));
    }

    [Fact]
    public async Task SuccessfulReleaseApplyEvenSameReleaseInvalidatesButArchivesHistory()
    {
        using var root = new StateRoot();
        var machine = new ManualUpdateWorkflowStateMachine();
        var store = root.Store(machine);

        var before = await store.LoadAsync();
        var firstOperationId = Guid.NewGuid();
        await store.ChangeAsync(snapshot => machine.QueueCheckSource(snapshot, firstOperationId));

        var committer = new FileReleaseApplyCommitter(root.Options);
        var package = new ReleasePackage(
            "same-release", "build", "oxide",
            new ReleaseArchive("rust.zip", new string('a', 64), 100),
            new ReleaseArchive("oxide.zip", new string('b', 64), 200));

        await committer.CommitAsync(package, Guid.NewGuid());
        var reset = await store.LoadAsync();

        Assert.NotEqual(before.WorkflowId, reset.WorkflowId);
        Assert.Empty(reset.OperationHistory);
        Assert.Equal(ManualUpdateWorkflowStatus.Idle, reset.Status);
        var archivedFirst = await store.FindOperationAsync(firstOperationId);
        Assert.Equal(firstOperationId, archivedFirst?.OperationId);
        Assert.Equal(ManualUpdateOperationStatus.Interrupted, archivedFirst?.Status);

        var secondId = Guid.NewGuid();
        await store.ChangeAsync(snapshot => machine.QueueCheckSource(snapshot, secondId));
        await committer.CommitAsync(package, Guid.NewGuid());

        var resetAgain = await root.Store(machine).LoadAsync();
        Assert.NotEqual(reset.WorkflowId, resetAgain.WorkflowId);
        Assert.Equal(firstOperationId, (await store.FindOperationAsync(firstOperationId))?.OperationId);
        Assert.Equal(secondId, (await store.FindOperationAsync(secondId))?.OperationId);
    }

    [Fact]
    public async Task CorruptedReleaseApplyEpochBlocksReadsWithoutDroppingWorkflow()
    {
        using var root = new StateRoot();
        var store = root.Store(new ManualUpdateWorkflowStateMachine());
        var workflow = await store.LoadAsync();
        var installedReleasePath = Path.Combine(root.Options.StateRoot, "installed-release.json");
        File.WriteAllText(installedReleasePath, "not valid JSON");

        await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync());
        Assert.True(File.Exists(root.WorkflowPath));
        Assert.Equal(workflow.WorkflowId,
            JsonDocument.Parse(File.ReadAllText(root.WorkflowPath))
                .RootElement.GetProperty("Workflow").GetProperty("WorkflowId").GetGuid());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueuedAndRunningOperationsRecoverAsInterruptedWithoutReplay(bool started)
    {
        using var root = new StateRoot();
        var machine = new ManualUpdateWorkflowStateMachine();
        var store = root.Store(machine);
        var id = Guid.NewGuid();
        await store.ChangeAsync(snapshot => machine.QueueCheckSource(snapshot, id));
        if (started)
        {
            await store.ChangeAsync(snapshot => machine.StartOperation(snapshot, id));
            await store.ChangeAsync(snapshot => machine.AppendOperationLog(
                snapshot, id, "interrupted here"));
        }

        var service = new ManualUpdateOrchestrator(
            root.Store(machine), machine,
            new RustServer.Control.Infrastructure.Operations.InMemoryOperationStore(TimeProvider.System),
            [], TimeProvider.System);
        await service.RecoverAfterRestartAsync();

        var recovered = await root.Store(machine).LoadAsync();
        Assert.Equal(ManualUpdateWorkflowStatus.Interrupted, recovered.Status);
        var operation = Assert.Single(recovered.OperationHistory);
        Assert.Equal(id, operation.OperationId);
        Assert.Equal(ManualUpdateOperationStatus.Interrupted, operation.Status);
        Assert.True(operation.RequiresReconciliation);
        Assert.Equal(started ? 1 : 0, operation.Logs.Count);

        await service.RecoverAfterRestartAsync();
        var again = await root.Store(machine).LoadAsync();
        Assert.Equal(recovered.WorkflowId, again.WorkflowId);
        Assert.Equal(ManualUpdateOperationStatus.Interrupted,
            Assert.Single(again.OperationHistory).Status);
    }
    internal sealed class StateRoot : IDisposable
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(), "manual-durable-" + Guid.NewGuid().ToString("N"));

        public ReleaseApplyOptions Options => new() { StateRoot = _root };
        public string WorkflowPath => Path.Combine(_root, "manual-update", "workflow.json");

        public FileManualUpdateWorkflowStore Store(ManualUpdateWorkflowStateMachine machine) =>
            new(Options, machine);

        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
    }
}
