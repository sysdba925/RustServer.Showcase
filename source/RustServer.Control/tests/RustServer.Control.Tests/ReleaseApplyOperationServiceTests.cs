using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Domain.Operations;
using RustServer.Control.Infrastructure.Operations;
using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Tests;

public sealed class ReleaseApplyOperationServiceTests
{
    [Fact]
    public void EnqueueReturnsOperationAndAttemptIdsAndRejectsConcurrentMutations()
    {
        var prefix = Path.Combine(Path.GetTempPath(), "release-operations-" + Guid.NewGuid().ToString("N"));
        var options = new ReleaseApplyOptions
        {
            Repository = "example/releases",
            RuntimeRoot = Path.Combine(prefix, "runtime"),
            CacheRoot = Path.Combine(prefix, "cache"),
            WorkspaceRoot = Path.Combine(prefix, "workspace"),
            StateRoot = Path.Combine(prefix, "state"),
                ProtectedPathsFile = ProtectedPathsTestPolicy.Create(prefix)
        };
        var tasks = new FakeTaskStore();
        var queue = new FakeQueue();
        var operations = new InMemoryOperationStore(TimeProvider.System);
        var service = new ReleaseApplyOperationService(options, tasks, queue, operations, TimeProvider.System, new ReleaseApplyExecutionGate());

        var task = service.Queue("tag-a", ReleaseApplyMode.Normal, null, false);

        Assert.NotEqual(Guid.Empty, task.OperationId);
        Assert.NotEqual(Guid.Empty, task.AttemptId);
        Assert.Equal(OperationStatus.Pending, task.Status);
        Assert.Equal(task.OperationId, queue.Enqueued.Single());
        Assert.Equal(task.AttemptId, operations.Get(task.OperationId)!.ReleaseApplyAttemptId);
        Assert.Equal(OperationType.ReleaseApply, operations.Get(task.OperationId)!.Type);
        Assert.Throws<ReleaseApplyQueueConflictException>(() =>
            service.Queue("tag-b", ReleaseApplyMode.Advanced, null, false));
    }

    private sealed class FakeTaskStore : IReleaseApplyTaskStore
    {
        private readonly Dictionary<Guid, ReleaseApplyTask> _items = [];
        public ReleaseApplyTask? Get(Guid id) => _items.GetValueOrDefault(id);
        public IReadOnlyList<ReleaseApplyTask> All() => _items.Values.ToArray();
        public bool HasActive() => _items.Values.Any(x => x.Status is OperationStatus.Pending or OperationStatus.Running);
        public void Create(ReleaseApplyTask task) => _items.Add(task.OperationId, task);
        public void Update(ReleaseApplyTask task) => _items[task.OperationId] = task;
    }

    private sealed class FakeQueue : IReleaseApplyTaskQueue
    {
        public List<Guid> Enqueued { get; } = [];
        public bool TryEnqueue(Guid operationId)
        {
            Enqueued.Add(operationId);
            return true;
        }

        public ValueTask<Guid> DequeueAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Enqueued[0]);
    }
}
