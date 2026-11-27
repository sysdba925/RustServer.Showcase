using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Application.ReleaseApply.States;
using RustServer.Control.Application.Servers;
using RustServer.Control.Domain.ReleaseApply;
using RustServer.Control.Domain.Servers;
using RustServer.Control.Domain.Operations;
using RustServer.Control.Infrastructure.Operations;
using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Tests;

public sealed class ReleaseApplyOrchestratorTests
{
    [Fact]
    public async Task NormalAndAdvanced_RunTheSameConcreteStateObjectsInOrder()
    {
        var normal = new Fixture();
        var automatic = await normal.Orchestrator.SelectAsync("release-1");
        var complete = await normal.Orchestrator.ApplyAllAsync(automatic.Id);

        var advanced = new Fixture();
        var manual = await advanced.Orchestrator.SelectAsync("release-1");
        for (var i = 0; i < 6; i++)
        {
            manual = await advanced.Orchestrator.AdvanceAsync(manual.Id);
        }

        Assert.Equal(ReleaseApplyStage.Completed, complete.Stage);
        Assert.Equal(ReleaseApplyStage.Completed, manual.Stage);
        Assert.Equal(
            new[] { "cache", "workspace", "rust", "oxide", "verify", "commit" },
            normal.Ports.Actions);
        Assert.Equal(normal.Ports.Actions, advanced.Ports.Actions);
        Assert.Equal(2, normal.Ports.ServerChecks);
        Assert.Equal(2, advanced.Ports.ServerChecks);
        Assert.Equal(1, normal.Ports.Commits);
        Assert.Equal(1, advanced.Ports.Commits);
        Assert.Equal(normal.Ports.Package, normal.Ports.CommittedPair);
    }

    [Fact]
    public async Task Advanced_ExecutesExactlyOneStatePerCall()
    {
        var f = new Fixture();
        var selected = await f.Orchestrator.SelectAsync("release-1");

        var downloaded = await f.Orchestrator.AdvanceAsync(selected.Id);
        Assert.Equal(ReleaseApplyStage.Downloaded, downloaded.Stage);
        Assert.Equal(new[] { "cache" }, f.Ports.Actions);

        var extracted = await f.Orchestrator.AdvanceAsync(selected.Id);
        Assert.Equal(ReleaseApplyStage.Extracted, extracted.Stage);
        Assert.Equal(new[] { "cache", "workspace" }, f.Ports.Actions);
        Assert.Null(f.Ports.CommittedPair);
    }

    [Theory]
    [InlineData(ReleaseApplyStage.Extracted)]
    [InlineData(ReleaseApplyStage.RustApplied)]
    public async Task ServerRunning_BlocksUnsafeStateWithoutPoisoningRetry(ReleaseApplyStage guardedStage)
    {
        var f = new Fixture();
        var selected = await f.Orchestrator.SelectAsync("release-1");

        while ((await f.Orchestrator.GetStateAsync())!.Stage != guardedStage)
        {
            await f.Orchestrator.AdvanceAsync(selected.Id);
        }

        f.Ports.ServerRunning = true;
        var actionsBefore = f.Ports.Actions.ToArray();
        await Assert.ThrowsAsync<ReleaseApplyTransitionException>(() =>
            f.Orchestrator.AdvanceAsync(selected.Id));

        var snapshot = (await f.Orchestrator.GetStateAsync())!;
        Assert.Equal(guardedStage, snapshot.Stage);
        Assert.Equal(ReleaseApplyExecution.Ready, snapshot.Execution);
        Assert.False(snapshot.RequiresReconciliation);
        Assert.Equal(actionsBefore, f.Ports.Actions);

        f.Ports.ServerRunning = false;
        var progressed = await f.Orchestrator.AdvanceAsync(selected.Id);
        Assert.NotEqual(guardedStage, progressed.Stage);
    }

    [Theory]
    [InlineData("rust", ReleaseApplyStage.Extracted)]
    [InlineData("oxide", ReleaseApplyStage.RustApplied)]
    [InlineData("commit", ReleaseApplyStage.Verified)]
    public async Task FailedMutation_DoesNotLieAboutRollbackOrBlindRetry(
        string action, ReleaseApplyStage expectedStage)
    {
        var f = new Fixture();
        var selected = await f.Orchestrator.SelectAsync("release-1");
        f.Ports.FailAt = action;

        var failed = await f.Orchestrator.ApplyAllAsync(selected.Id);

        Assert.Equal(expectedStage, failed.Stage);
        Assert.Equal(ReleaseApplyExecution.Failed, failed.Execution);
        Assert.True(failed.RequiresReconciliation);
        Assert.Equal(1, f.Ports.Actions.Count(x => x == action));
        await Assert.ThrowsAsync<ReleaseApplyTransitionException>(() =>
            f.Orchestrator.AdvanceAsync(selected.Id));
        await Assert.ThrowsAsync<ReleaseApplyTransitionException>(() =>
            f.Orchestrator.SelectAsync("release-1", replaceExisting: true));
        Assert.Equal(1, f.Ports.Actions.Count(x => x == action));
    }

    [Fact]
    public async Task FailedVerification_RetriesWithoutReapplyingRustOrOxide()
    {
        var f = new Fixture();
        var selected = await f.Orchestrator.SelectAsync("release-1");
        f.Ports.FailAt = "verify";

        var failed = await f.Orchestrator.ApplyAllAsync(selected.Id);

        Assert.Equal(ReleaseApplyStage.OxideApplied, failed.Stage);
        Assert.False(failed.RequiresReconciliation);
        Assert.Null(f.Ports.CommittedPair);

        f.Ports.FailAt = null;
        var completed = await f.Orchestrator.ApplyAllAsync(selected.Id);
        Assert.Equal(ReleaseApplyStage.Completed, completed.Stage);
        Assert.Equal(1, f.Ports.Actions.Count(x => x == "rust"));
        Assert.Equal(1, f.Ports.Actions.Count(x => x == "oxide"));
        Assert.Equal(2, f.Ports.Actions.Count(x => x == "verify"));
        Assert.Equal(1, f.Ports.Commits);
    }

    [Fact]
    public async Task DownloadFailure_IsRetryable_AndRetainsAttempt()
    {
        var f = new Fixture();
        var selected = await f.Orchestrator.SelectAsync("release-1");
        f.Ports.FailAt = "cache";

        var failed = await f.Orchestrator.AdvanceAsync(selected.Id);
        Assert.Equal(ReleaseApplyStage.Selected, failed.Stage);
        Assert.False(failed.RequiresReconciliation);

        f.Ports.FailAt = null;
        var succeeded = await f.Orchestrator.AdvanceAsync(selected.Id);
        Assert.Equal(selected.Id, succeeded.Id);
        Assert.Equal(ReleaseApplyStage.Downloaded, succeeded.Stage);
    }

    [Fact]
    public async Task SamePublishedPair_CanBeReappliedFromACompletelyNewAttempt()
    {
        var f = new Fixture();
        var first = await f.Orchestrator.SelectAsync("release-1");
        await f.Orchestrator.ApplyAllAsync(first.Id);

        var again = await f.Orchestrator.SelectAsync("release-1");
        Assert.NotEqual(first.Id, again.Id);
        await f.Orchestrator.ApplyAllAsync(again.Id);

        Assert.Equal(2, f.Ports.Commits);
    }

    [Fact]
    public async Task ReplacingUnfinishedAttemptRequiresConfirmationAndInvalidatesOldAttempt()
    {
        var f = new Fixture();
        var first = await f.Orchestrator.SelectAsync("release-1");
        await Assert.ThrowsAsync<ReleaseApplyTransitionException>(() =>
            f.Orchestrator.SelectAsync("release-1"));

        var replacement = await f.Orchestrator.SelectAsync("release-1", replaceExisting: true);
        Assert.NotEqual(first.Id, replacement.Id);
        await Assert.ThrowsAsync<ReleaseApplyTransitionException>(() =>
            f.Orchestrator.AdvanceAsync(first.Id));
    }

    [Fact]
    public async Task InterruptedRunningAttempt_CannotBeContinuedOrDiscardedBlindly()
    {
        var f = new Fixture();
        var selected = await f.Orchestrator.SelectAsync("release-1");
        f.Ports.Current = f.Machine.Begin(selected);

        await Assert.ThrowsAsync<ReleaseApplyTransitionException>(() =>
            f.Orchestrator.AdvanceAsync(selected.Id));
        await Assert.ThrowsAsync<ReleaseApplyTransitionException>(() =>
            f.Orchestrator.SelectAsync("release-1", replaceExisting: true));
    }

    [Fact]
    public async Task ResetAfterFailedRustApply_AllowsFreshAttemptWithoutReplayingPartialStep()
    {
        var fixture = new Fixture();
        var first = await fixture.Orchestrator.SelectAsync("release-1");
        fixture.Ports.FailAt = "rust";

        var failed = await fixture.Orchestrator.ApplyAllAsync(first.Id);

        Assert.Equal(ReleaseApplyExecution.Failed, failed.Execution);
        Assert.True(failed.RequiresReconciliation);

        await fixture.Orchestrator.ResetAsync();

        Assert.Null(await fixture.Orchestrator.GetStateAsync());
        await Assert.ThrowsAsync<ReleaseApplyTransitionException>(
            () => fixture.Orchestrator.AdvanceAsync(first.Id));

        fixture.Ports.FailAt = null;
        var replacement = await fixture.Orchestrator.SelectAsync("release-1");

        Assert.NotEqual(first.Id, replacement.Id);
        Assert.Equal(ReleaseApplyStage.Selected, replacement.Stage);

        var completed = await fixture.Orchestrator.ApplyAllAsync(replacement.Id);

        Assert.Equal(ReleaseApplyStage.Completed, completed.Stage);
        Assert.Equal(2, fixture.Ports.Actions.Count(action => action == "rust"));
        Assert.Equal(2, fixture.Ports.Actions.Count(action => action == "cache"));
    }

    [Fact]
    public async Task ResetClearsInterruptedRunningSnapshotAndIsIdempotent()
    {
        var fixture = new Fixture();
        var attempt = await fixture.Orchestrator.SelectAsync("release-1");
        fixture.Ports.Current = fixture.Machine.Begin(attempt);

        await fixture.Orchestrator.ResetAsync();
        await fixture.Orchestrator.ResetAsync();

        Assert.Null(await fixture.Orchestrator.GetStateAsync());

        var fresh = await fixture.Orchestrator.SelectAsync("release-1");

        Assert.NotEqual(attempt.Id, fresh.Id);
        Assert.Equal(ReleaseApplyStage.Selected, fresh.Stage);
    }

    [Fact]
    public async Task ResetCancelsQueuedOperationAndReleasesMutationForFreshAttempt()
    {
        var fixture = new Fixture();
        var first = await fixture.Orchestrator.SelectAsync("release-1");
        var operations = new InMemoryOperationStore(TimeProvider.System);
        var operation = operations.TryCreateServerMutation(OperationType.ReleaseApply);

        Assert.NotNull(operation);

        var taskStore = new ResetTaskStore();
        var task = new ReleaseApplyTask(
            operation.Id, first.Id, "release-1", ReleaseApplyMode.Normal,
            false, false, OperationStatus.Pending, TimeProvider.System.GetUtcNow(),
            null, null, null);
        taskStore.Create(task);

        using var gate = new ReleaseApplyExecutionGate();
        var reset = new ReleaseApplyResetService(
            gate, fixture.Orchestrator, taskStore, operations, TimeProvider.System);

        await reset.ResetAsync();

        Assert.Null(await fixture.Orchestrator.GetStateAsync());
        Assert.Equal(OperationStatus.Failed, taskStore.Get(operation.Id)!.Status);
        Assert.Equal(OperationStatus.Failed, operations.Get(operation.Id)!.Status);
        Assert.Contains("Reset Release", taskStore.Get(operation.Id)!.Error);
        Assert.NotNull(operations.TryCreateServerMutation(OperationType.ReleaseApply));

        var next = await fixture.Orchestrator.SelectAsync("release-1");

        Assert.NotEqual(first.Id, next.Id);
        Assert.Equal(ReleaseApplyStage.Selected, next.Stage);
    }

    [Fact]
    public async Task ResetClearsOrphanedRunningTaskAfterRestart()
    {
        var fixture = new Fixture();
        var attempt = await fixture.Orchestrator.SelectAsync("release-1");
        fixture.Ports.Current = fixture.Machine.Begin(attempt);

        var operations = new InMemoryOperationStore(TimeProvider.System);
        var taskStore = new ResetTaskStore();
        var operationId = Guid.NewGuid();
        taskStore.Create(new ReleaseApplyTask(
            operationId, attempt.Id, "release-1", ReleaseApplyMode.Normal,
            false, false, OperationStatus.Running, TimeProvider.System.GetUtcNow(),
            TimeProvider.System.GetUtcNow(), null, null));

        using var gate = new ReleaseApplyExecutionGate();
        var reset = new ReleaseApplyResetService(
            gate, fixture.Orchestrator, taskStore, operations, TimeProvider.System);

        await reset.ResetAsync();

        Assert.Equal(OperationStatus.Failed, taskStore.Get(operationId)!.Status);
        Assert.Equal(OperationStatus.Failed, operations.Get(operationId)!.Status);
        Assert.Null(await fixture.Orchestrator.GetStateAsync());

        var fresh = await fixture.Orchestrator.SelectAsync("release-1");

        Assert.NotEqual(attempt.Id, fresh.Id);
    }

    [Fact]
    public async Task ResetCannotInterruptActivelyExecutingReleaseOperation()
    {
        var fixture = new Fixture();
        var selected = await fixture.Orchestrator.SelectAsync("release-1");
        var operations = new InMemoryOperationStore(TimeProvider.System);
        var taskStore = new ResetTaskStore();

        using var gate = new ReleaseApplyExecutionGate();
        var reset = new ReleaseApplyResetService(
            gate, fixture.Orchestrator, taskStore, operations, TimeProvider.System);

        Assert.True(gate.TryEnter());

        try
        {
            await Assert.ThrowsAsync<ReleaseApplyQueueConflictException>(
                () => reset.ResetAsync());

            Assert.Equal(selected.Id, (await fixture.Orchestrator.GetStateAsync())!.Id);
        }
        finally
        {
            gate.Exit();
        }

        await reset.ResetAsync();

        Assert.Null(await fixture.Orchestrator.GetStateAsync());
    }

    private sealed class ResetTaskStore : IReleaseApplyTaskStore
    {
        private readonly Dictionary<Guid, ReleaseApplyTask> _tasks = [];

        public ReleaseApplyTask? Get(Guid operationId)
        {
            return _tasks.GetValueOrDefault(operationId);
        }

        public IReadOnlyList<ReleaseApplyTask> All()
        {
            return _tasks.Values.ToArray();
        }

        public bool HasActive()
        {
            return _tasks.Values.Any(
                task => task.Status is OperationStatus.Pending or OperationStatus.Running);
        }

        public void Create(ReleaseApplyTask task)
        {
            _tasks.Add(task.OperationId, task);
        }

        public void Update(ReleaseApplyTask task)
        {
            _tasks[task.OperationId] = task;
        }
    }

    private sealed class Fixture
    {
        public FakePorts Ports { get; } = new();

        public ReleaseApplyStateMachine Machine { get; } = ReleaseApplyStateMachine.CreateDefault();

        public ReleaseApplyOrchestrator Orchestrator { get; }

        public Fixture()
        {
            var context = new ReleaseApplyContext(
                Ports, Ports, Ports, Ports, Ports, Ports, Ports, Ports);
            Orchestrator = new ReleaseApplyOrchestrator(Machine, context, Ports, Ports);
        }
    }

    private sealed class FakePorts :
        IReleaseRemoteStorage,
        IReleaseArchiveCache,
        IReleaseWorkspace,
        IRustRuntimeApplier,
        IOxideRuntimeApplier,
        IReleaseInstallationVerifier,
        IReleaseApplyCommitter,
        IReleaseApplySessionStore,
        IServerControl,
        IServerMutationLock
    {
        private static readonly string Hash = new('b', 64);
        private bool _locked;

        public ReleasePackage Package { get; } = new(
            "release-1", "26139947", "2.0.7839",
            new ReleaseArchive("rust.zip", Hash, 100),
            new ReleaseArchive("oxide.zip", Hash, 100));

        public ReleasePackage? CommittedPair { get; private set; }
        public ReleaseApplySession? Current { get; set; }
        public List<string> Actions { get; } = [];
        public bool ServerRunning { get; set; }
        public string? FailAt { get; set; }
        public int ServerChecks { get; private set; }
        public int Commits { get; private set; }

        public Task<IReadOnlyList<ReleaseSummary>> ListReleasesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ReleaseSummary>>([new ReleaseSummary(Package.ReleaseId, Package.ReleaseId)]);

        public Task<ReleasePackage> GetReleaseAsync(string releaseId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Package);

        public Task<Stream> OpenArchiveAsync(
            string releaseId, ReleaseArchive archive, CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream>(new MemoryStream());

        public Task EnsureCachedAsync(
            ReleasePackage release, IReleaseRemoteStorage remote, CancellationToken cancellationToken = default)
        {
            Assert.Same(this, remote);
            Record("cache");
            return Task.CompletedTask;
        }

        public Task PrepareAsync(
            Guid attemptId, ReleasePackage release, CancellationToken cancellationToken = default)
        {
            Record("workspace");
            return Task.CompletedTask;
        }

        public Task<ReleaseWorkspaceRoots> GetRootsAsync(
            Guid attemptId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ReleaseWorkspaceRoots("/temp/rust", "/temp/oxide"));

        Task IRustRuntimeApplier.ValidateAsync(string cleanRustRoot, CancellationToken cancellationToken)
        {
            Assert.Equal("/temp/rust", cleanRustRoot);
            return Task.CompletedTask;
        }

        Task IRustRuntimeApplier.ApplyAsync(string cleanRustRoot, CancellationToken cancellationToken)
        {
            Assert.Equal("/temp/rust", cleanRustRoot);
            Record("rust");
            return Task.CompletedTask;
        }

        Task IOxideRuntimeApplier.ApplyAsync(string cleanOxideRoot, CancellationToken cancellationToken)
        {
            Assert.Equal("/temp/oxide", cleanOxideRoot);
            Record("oxide");
            return Task.CompletedTask;
        }

        public Task VerifyAsync(ReleasePackage release, Guid attemptId, CancellationToken cancellationToken = default)
        {
            Record("verify");
            return Task.CompletedTask;
        }

        public Task CommitAsync(
            ReleasePackage release, Guid attemptId, CancellationToken cancellationToken = default)
        {
            Record("commit");
            CommittedPair = release;
            Commits++;
            return Task.CompletedTask;
        }

        public Task<ReleaseApplySession?> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Current);

        public Task SaveAsync(ReleaseApplySession session, CancellationToken cancellationToken = default)
        {
            Assert.True(_locked);
            Current = session;
            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            Assert.True(_locked);
            Current = null;
            return Task.CompletedTask;
        }

        public Task<ServerStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            Assert.True(_locked);
            ServerChecks++;
            return Task.FromResult(new ServerStatus(ServerRunning, false));
        }

        public Task<ServerStatus> StartAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<ServerStatus> StopAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<ServerStatus> RestartAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async Task ExecuteAsync(Func<Task> operation, CancellationToken cancellationToken = default)
        {
            await EnterAsync(async () =>
            {
                await operation();
                return true;
            });
        }

        public Task<T> ExecuteAsync<T>(
            Func<Task<T>> operation, CancellationToken cancellationToken = default) => EnterAsync(operation);

        private async Task<T> EnterAsync<T>(Func<Task<T>> operation)
        {
            Assert.False(_locked);
            _locked = true;
            try
            {
                return await operation();
            }
            finally
            {
                _locked = false;
            }
        }

        private void Record(string action)
        {
            Assert.True(_locked);
            Actions.Add(action);
            if (FailAt == action)
            {
                throw new InvalidOperationException($"Simulated {action} failure");
            }
        }
    }
}
