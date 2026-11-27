using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Application.ManualUpdate.States;
using RustServer.Control.Application.Servers;
using RustServer.Control.Domain.ManualUpdate;
using RustServer.Control.Domain.Servers;
using RustServer.Control.Infrastructure.ManualUpdate;
using RustServer.Control.Infrastructure.Operations;
using RustServer.Control.Infrastructure.ReleaseApply;
using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Tests.ManualUpdate;

public sealed class ApplyRustExecutionTests
{
    [Fact]
    public async Task AppliesVerifiedRustAndPreservesUserDataBeforeWaitingForOxide()
    {
        using var fixture = new Fixture();
        await fixture.PrepareAsync();
        var saved = Path.Combine(fixture.Options.RuntimeRoot, "server", "identity", "world.sav");
        var config = Path.Combine(fixture.Options.RuntimeRoot, "cfg", "server.cfg");
        var plugin = Path.Combine(fixture.Options.RuntimeRoot, "oxide", "plugins", "myplugin.cs");
        foreach (var path in new[] { saved, config, plugin })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "keep");
        }

        var obsolete = Path.Combine(fixture.Options.RuntimeRoot,
            "RustDedicated_Data", "Managed", "obsolete.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(obsolete)!);
        File.WriteAllText(obsolete, "obsolete");

        var state = await fixture.ExecuteAsync(isRunning: false);

        var operation = state.OperationHistory[^1];
        Assert.Equal(ManualUpdateOperationStatus.Completed, operation.Status);
        Assert.Equal(100, operation.Progress);
        Assert.Equal("2345", Assert.IsType<ApplyRustResult>(operation.Result).RustBuildId);
        Assert.Equal([ManualUpdateStage.Source, ManualUpdateStage.UpdateRust, ManualUpdateStage.ApplyRust],
            state.CompletedStages);
        Assert.IsType<OxideState>(new ManualUpdateContext(state).CurrentState);
        Assert.Equal(ManualUpdateWorkflowStatus.WaitingForOperator, state.Status);
        Assert.Single(state.OperationHistory, item => item.Type == ManualUpdateOperationType.ApplyRust);
        Assert.Equal("new Rust", File.ReadAllText(Path.Combine(fixture.Options.RuntimeRoot, "RustDedicated")));
        Assert.Equal("new assembly", File.ReadAllText(Path.Combine(fixture.Options.RuntimeRoot,
            "RustDedicated_Data", "Managed", "Assembly-CSharp.dll")));
        Assert.False(File.Exists(obsolete));
        foreach (var path in new[] { saved, config, plugin })
        {
            Assert.Equal("keep", File.ReadAllText(path));
        }

        Assert.Equal(ManualUpdateOperationStatus.Completed,
            (await fixture.Store.LoadAsync()).OperationHistory[^1].Status);
        Assert.NotNull(state.Drafts.Rust);
        Assert.Null(state.Drafts.Oxide);
        Assert.DoesNotContain(state.OperationHistory,
            item => item.Type is ManualUpdateOperationType.ApplyOxide or ManualUpdateOperationType.PublishRelease);
    }

    [Fact]
    public async Task MissingCfgInSourceAnd34SteamCmdAiFilesPreserveUserCfgAndVerifyNewBuild()
    {
        using var fixture = new Fixture();
        await fixture.PrepareAsync(steamCmdCreatedAi: true);
        using (var original = ZipFile.OpenRead(Path.Combine(
                   Path.GetDirectoryName(fixture.Options.RuntimeRoot)!, "source.zip")))
        {
            Assert.DoesNotContain(original.Entries,
                entry => entry.FullName.StartsWith("cfg/", StringComparison.OrdinalIgnoreCase));
        }

        var runtime = fixture.Options.RuntimeRoot;
        var userCfg = Path.Combine(runtime, "cfg", "server.cfg");
        var userCustom = Path.Combine(runtime, "cfg", "operator", "preserved.json");
        var previousAi = Path.Combine(runtime, "cfg", "ai", "obsolete-ai.cfg");
        foreach (var filename in new[] { userCfg, userCustom, previousAi })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filename)!);
            File.WriteAllText(filename, filename == previousAi ? "obsolete" : "operator-data");
        }

        var existingWorld = Path.Combine(runtime, "server", "identity", "world.sav");
        var oxidePlugin = Path.Combine(runtime, "oxide", "plugins", "custom.cs");
        foreach (var filename in new[] { existingWorld, oxidePlugin })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filename)!);
            File.WriteAllText(filename, "protected-data");
        }

        var result = await fixture.ExecuteAsync(isRunning: false);
        Assert.Equal(ManualUpdateWorkflowStatus.WaitingForOperator, result.Status);
        Assert.Contains(ManualUpdateStage.ApplyRust, result.CompletedStages);
        Assert.Equal("2345", Assert.IsType<ApplyRustResult>(
            result.StageResults.ApplyRust).RustBuildId);
        Assert.False(result.OperationHistory[^1].RequiresReconciliation);

        Assert.Equal("operator-data", File.ReadAllText(userCfg));
        Assert.Equal("operator-data", File.ReadAllText(userCustom));
        Assert.Equal("protected-data", File.ReadAllText(existingWorld));
        Assert.Equal("protected-data", File.ReadAllText(oxidePlugin));
        Assert.False(File.Exists(previousAi));
        var aiFiles = Directory.GetFiles(Path.Combine(runtime, "cfg", "ai"), "*.cfg");
        Assert.Equal(34, aiFiles.Length);
        for (var number = 0; number < 34; number++)
        {
            Assert.Equal($"new-ai-{number:D2}", File.ReadAllText(
                Path.Combine(runtime, "cfg", "ai", $"ai-{number:D2}.cfg")));
        }

        Assert.Equal("new Rust", File.ReadAllText(Path.Combine(runtime, "RustDedicated")));
        Assert.Null(result.LastError);
    }

    [Fact]
    public async Task InvalidProtectedPathsFailsBeforeRuntimeWriteWithoutReconciliation()
    {
        using var fixture = new Fixture();
        await fixture.PrepareAsync();

        var runtimeRust = Path.Combine(fixture.Options.RuntimeRoot, "RustDedicated");
        File.WriteAllText(runtimeRust, "original Rust");
        File.WriteAllText(fixture.Options.ProtectedPathsFile, "{ invalid json");

        var state = await fixture.ExecuteAsync(isRunning: false);
        var operation = state.OperationHistory[^1];

        Assert.Equal(ManualUpdateOperationStatus.Failed, operation.Status);
        Assert.False(operation.RequiresReconciliation);
        Assert.Equal("InvalidPreparedRust", operation.Error?.Code);
        Assert.DoesNotContain(ManualUpdateStage.ApplyRust, state.CompletedStages);
        Assert.Null(state.StageResults.ApplyRust);
        Assert.Equal("original Rust", File.ReadAllText(runtimeRust));
    }

    [Fact]
    public async Task RunningServerBlocksApplyWithoutTouchingRuntime()
    {
        using var fixture = new Fixture();
        await fixture.PrepareAsync();
        var rust = Path.Combine(fixture.Options.RuntimeRoot, "RustDedicated");
        File.WriteAllText(rust, "old Rust");

        var state = await fixture.ExecuteAsync(isRunning: true);
        var operation = state.OperationHistory[^1];

        Assert.Equal(ManualUpdateOperationStatus.Failed, operation.Status);
        Assert.Equal("ServerMustBeStopped", operation.Error?.Code);
        Assert.False(operation.RequiresReconciliation);
        Assert.Equal("old Rust", File.ReadAllText(rust));
        Assert.Equal([ManualUpdateStage.Source, ManualUpdateStage.UpdateRust], state.CompletedStages);
        Assert.IsType<ApplyRustState>(new ManualUpdateContext(state).CurrentState);
        Assert.Null(state.StageResults.ApplyRust);
        Assert.Equal("ServerMustBeStopped", (await fixture.Store.LoadAsync()).LastError?.Code);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(), "apply-rust-" + Guid.NewGuid().ToString("N"));
        private readonly ManualUpdateWorkflowStateMachine _machine = new();
        private readonly ReleaseApplyFileLayout _layout;
        public ReleaseApplyOptions Options { get; }
        public FileManualUpdateWorkflowStore Store { get; }

        public Fixture()
        {
            Options = new ReleaseApplyOptions
            {
                Repository = "example/releases",
                RuntimeRoot = Path.Combine(_root, "runtime"),
                WorkspaceRoot = Path.Combine(_root, "workspace"),
                CacheRoot = Path.Combine(_root, "cache"),
                StateRoot = Path.Combine(_root, "state"),
                ProtectedPathsFile = Path.Combine(_root, "protected-paths.json")
            };
            foreach (var dir in new[]
                { Options.RuntimeRoot, Options.WorkspaceRoot, Options.CacheRoot, Options.StateRoot })
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(Options.ProtectedPathsFile, """
                {
                  "version": 1,
                  "rules": [
                    { "path": "server/", "action": "deny-rust" },
                    { "path": "oxide/", "action": "deny-rust" },
                    { "path": "cfg/", "action": "merge-preserve-existing" },
                    { "path": "cfg/ai/", "action": "replace-from-rust" }
                  ]
                }
                """);

            _layout = new ReleaseApplyFileLayout(Options);
            Store = new FileManualUpdateWorkflowStore(Options, _machine);
        }

        public async Task PrepareAsync(bool steamCmdCreatedAi = false)
        {
            var preparationId = Guid.NewGuid();
            var workspace = _layout.RustWorkspace(preparationId);
            var managed = Path.Combine(workspace, "RustDedicated_Data", "Managed");
            Directory.CreateDirectory(managed);
            File.WriteAllText(Path.Combine(workspace, "RustDedicated"), "new Rust");
            File.WriteAllText(Path.Combine(managed, "Assembly-CSharp.dll"), "new assembly");

            if (steamCmdCreatedAi)
            {
                // The original published archive intentionally has no cfg directory.
                var oldSource = Path.Combine(_root, "clean-published-source");
                Directory.CreateDirectory(oldSource);
                File.WriteAllText(Path.Combine(oldSource, "RustDedicated"), "old Rust");
                ZipFile.CreateFromDirectory(oldSource, Path.Combine(_root, "source.zip"));

                // After SteamCMD, the new clean workspace contains 34 generated cfg/ai files.
                var ai = Path.Combine(workspace, "cfg", "ai");
                Directory.CreateDirectory(ai);
                for (var number = 0; number < 34; number++)
                {
                    File.WriteAllText(Path.Combine(ai, $"ai-{number:D2}.cfg"), $"new-ai-{number:D2}");
                }

                File.WriteAllText(Path.Combine(workspace, "cfg", "server.cfg"),
                    "Rust default must not replace a user configuration");
            }

            var draftPath = Path.Combine(Options.CacheRoot,
                "manual-update-drafts", preparationId.ToString("N"), "rust.zip");
            Directory.CreateDirectory(Path.GetDirectoryName(draftPath)!);
            ZipFile.CreateFromDirectory(workspace, draftPath);
            var bytes = await File.ReadAllBytesAsync(draftPath);
            var draft = new ManualUpdateDraftArtifact(
                draftPath, Convert.ToHexString(SHA256.HashData(bytes)), bytes.Length);

            await Store.ChangeAsync(snapshot =>
            {
                var sourceId = Guid.NewGuid();
                snapshot = _machine.StartOperation(_machine.QueueCheckSource(snapshot, sourceId), sourceId);
                snapshot = _machine.AdvanceOperation(snapshot, sourceId,
                    CheckSourceStep.ValidatingAppliedRelease, "Checking source");
                snapshot = _machine.AdvanceOperation(snapshot, sourceId,
                    CheckSourceStep.CheckingCleanArchive, "Checking archive");
                snapshot = _machine.CompleteOperation(snapshot, sourceId,
                    new CheckSourceResult("published", "1234", Path.Combine(_root, "source.zip")));

                snapshot = _machine.StartOperation(_machine.QueuePrepareRust(
                    snapshot, preparationId, ManualUpdatePreparationMode.SteamCMD), preparationId);
                snapshot = _machine.AdvanceOperation(snapshot, preparationId,
                    PrepareRustStep.Validating, "Validate");
                snapshot = _machine.AdvanceOperation(snapshot, preparationId,
                    PrepareRustStep.RestoringWorkspace, "Restore");
                snapshot = _machine.AdvanceOperation(snapshot, preparationId,
                    PrepareRustStep.UpdatingWithSteamCMD, "Update");
                snapshot = _machine.AdvanceOperation(snapshot, preparationId,
                    PrepareRustStep.CreatingRustDraft, "Draft");
                snapshot = _machine.AdvanceOperation(snapshot, preparationId,
                    PrepareRustStep.Verifying, "Verify");
                return _machine.CompleteOperation(snapshot, preparationId,
                    new PrepareRustResult(ManualUpdatePreparationMode.SteamCMD,
                        "2345", workspace, draft));
            });
        }

        public async Task<ManualUpdateWorkflowSnapshot> ExecuteAsync(bool isRunning)
        {
            var queue = new ApplyRustExecutionQueue();
            var orchestrator = new ManualUpdateOrchestrator(
                Store, _machine, new InMemoryOperationStore(TimeProvider.System),
                [queue], TimeProvider.System);
            using var worker = new ApplyRustExecutionWorker(
                queue, orchestrator, Options, _layout, new FixedServer(isRunning),
                new ServerMutationLock(), new RustRuntimeApplier(Options),
                NullLogger<ApplyRustExecutionWorker>.Instance);
            await worker.StartAsync(CancellationToken.None);
            try
            {
                var accepted = await orchestrator.SubmitAsync(ManualUpdateOperationType.ApplyRust);
                Assert.Equal(ManualUpdateSubmissionStatus.Accepted, accepted.Status);

                for (var i = 0; i < 200; i++)
                {
                    var state = await Store.LoadAsync();
                    if (state.OperationHistory[^1].Status is
                        ManualUpdateOperationStatus.Completed or ManualUpdateOperationStatus.Failed)
                    {
                        return state;
                    }

                    await Task.Delay(25);
                }

                throw new TimeoutException("ApplyRust did not finish.");
            }
            finally
            {
                await worker.StopAsync(CancellationToken.None);
            }
        }

        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
    }

    private sealed class FixedServer(bool running) : IServerControl
    {
        public Task<ServerStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ServerStatus(running, false));

        public Task<ServerStatus> StartAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("ApplyRust must not start the server.");
        public Task<ServerStatus> StopAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("ApplyRust must not stop the server.");
        public Task<ServerStatus> RestartAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("ApplyRust must not restart the server.");
    }
}
