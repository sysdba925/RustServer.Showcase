using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Domain.ManualUpdate;
using RustServer.Control.Domain.Operations;
using RustServer.Control.Infrastructure.Operations;
using RustServer.Control.Tests.ManualUpdate;

namespace RustServer.Control.Tests.ManualUpdate;

public sealed class ManualUpdateCommandInfrastructureTests
{
    [Fact]
    public async Task QueuePersistsBeforeDispatchAndBlocksReleaseApplyAndOtherCommands()
    {
        using var root = new ManualUpdateDurableInfrastructureTests.StateRoot();
        var operations = new InMemoryOperationStore(TimeProvider.System);
        var recorded = new RecordingPort(
            ManualUpdateOperationType.CheckSource,
            id => root.Store(new ManualUpdateWorkflowStateMachine())
                .FindOperationAsync(id).GetAwaiter().GetResult() is
                { Status: ManualUpdateOperationStatus.Queued });
        var service = Create(root, operations, [recorded]);
        var result = await new CheckSourceCommandHandler(service).HandleAsync();

        Assert.Equal(ManualUpdateSubmissionStatus.Accepted, result.Status);
        Assert.True(result.OperationId.HasValue);
        Assert.Equal(result.WorkflowId, (await service.ReadStateAsync()).WorkflowId);
        Assert.Equal([result.OperationId!.Value], recorded.Dispatched);
        Assert.Equal(OperationStatus.Pending, operations.Get(result.OperationId.Value)?.Status);
        Assert.Null(operations.TryCreateServerMutation(OperationType.ReleaseApply));
        Assert.Null(operations.TryCreateServerMutation(OperationType.RustUpdate));

        var second = await new CheckSourceCommandHandler(service).HandleAsync();
        Assert.Equal(ManualUpdateSubmissionStatus.Conflict, second.Status);
        Assert.Single((await service.ReadStateAsync()).OperationHistory);
    }

    [Fact]
    public async Task PersistenceFailureNeverAcceptsAndReleasesGlobalReservation()
    {
        var operations = new InMemoryOperationStore(TimeProvider.System);
        var machine = new ManualUpdateWorkflowStateMachine();
        var store = new RustServer.Control.Infrastructure.ManualUpdate.FileManualUpdateWorkflowStore(
            new RustServer.Control.Infrastructure.ReleaseApply.ReleaseApplyOptions(), machine);
        var orchestrator = new ManualUpdateOrchestrator(
            store, machine, operations,
            [new RecordingPort(ManualUpdateOperationType.CheckSource, _ => true)],
            TimeProvider.System);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            orchestrator.SubmitAsync(ManualUpdateOperationType.CheckSource));
        Assert.False(operations.HasActiveServerMutation());
    }

    [Fact]
    public async Task FailedDispatchNeverReturnsAcceptedAndIsPersistedAsFailed()
    {
        using var root = new ManualUpdateDurableInfrastructureTests.StateRoot();
        var operations = new InMemoryOperationStore(TimeProvider.System);
        var service = Create(root, operations,
            [new RecordingPort(ManualUpdateOperationType.CheckSource, _ => false)]);

        var result = await service.SubmitAsync(ManualUpdateOperationType.CheckSource);
        Assert.Equal(ManualUpdateSubmissionStatus.NotImplemented, result.Status);
        Assert.Null(result.OperationId);
        var history = (await service.ReadStateAsync()).OperationHistory;
        Assert.Single(history);
        Assert.Equal(ManualUpdateOperationStatus.Failed, history[0].Status);
        Assert.False(operations.HasActiveServerMutation());
    }

    [Fact]
    public async Task ExplicitRetryUsesNewOperationIdentityWithoutReplayingOldOperation()
    {
        using var root = new ManualUpdateDurableInfrastructureTests.StateRoot();
        var operations = new InMemoryOperationStore(TimeProvider.System);
        var port = new RecordingPort(ManualUpdateOperationType.CheckSource, _ => true);
        var service = Create(root, operations, [port]);

        var first = await service.SubmitAsync(ManualUpdateOperationType.CheckSource);
        Assert.Equal(ManualUpdateSubmissionStatus.Accepted, first.Status);
        await service.FailAsync(first.OperationId!.Value,
            new ManualUpdateError("NotStarted", "Not executed"), requiresReconciliation: false);

        var retry = await service.RetryAsync(first.OperationId.Value);
        Assert.Equal(ManualUpdateSubmissionStatus.Accepted, retry.Status);
        Assert.NotEqual(first.OperationId, retry.OperationId);
        Assert.Equal([first.OperationId!.Value, retry.OperationId!.Value], port.Dispatched);

        var state = await service.ReadStateAsync();
        Assert.Equal(2, state.OperationHistory.Count);
        Assert.Equal(ManualUpdateOperationStatus.Failed, state.OperationHistory[0].Status);
        Assert.Equal(ManualUpdateOperationStatus.Queued, state.OperationHistory[1].Status);
    }

    private static ManualUpdateOrchestrator Create(
        ManualUpdateDurableInfrastructureTests.StateRoot root,
        InMemoryOperationStore operations,
        IEnumerable<IManualUpdateExecutionPort> ports)
    {
        var machine = new ManualUpdateWorkflowStateMachine();
        return new ManualUpdateOrchestrator(root.Store(machine), machine, operations, ports, TimeProvider.System);
    }

    private sealed class RecordingPort(
        ManualUpdateOperationType type,
        Func<Guid, bool> onDispatch) : IManualUpdateExecutionPort
    {
        public ManualUpdateOperationType Type { get; } = type;
        public List<Guid> Dispatched { get; } = [];

        public bool TryDispatch(Guid operationId)
        {
            Dispatched.Add(operationId);
            return onDispatch(operationId);
        }
    }
}
