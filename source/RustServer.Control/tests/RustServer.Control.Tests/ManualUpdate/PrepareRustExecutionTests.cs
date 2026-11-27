using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Application.ManualUpdate.States;
using RustServer.Control.Application.Processes;
using RustServer.Control.Domain.ManualUpdate;
using RustServer.Control.Domain.ReleaseApply;
using RustServer.Control.Infrastructure.ManualUpdate;
using RustServer.Control.Infrastructure.Operations;
using RustServer.Control.Infrastructure.ReleaseApply;
using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Tests.ManualUpdate;

public sealed class PrepareRustExecutionTests
{
    [Theory]
    [InlineData(ManualUpdatePreparationMode.SteamCMD)]
    [InlineData(ManualUpdatePreparationMode.KeepCurrent)]
    public async Task PreparationProducesDurableWorkspaceAndVerifiedDraftWithoutChangingRuntime(
        ManualUpdatePreparationMode mode)
    {
        using var fixture = new PreparationRoot();
        await fixture.InitializeAsync();
        var executor = new DelegatingProcessExecutor((request, _) =>
        {
            if (request.FileName == "setfacl")
            {
                Assert.Equal(["-R", "-m", "u:1000:rwX"], request.Arguments.Take(3));
                return Task.FromResult(new ProcessExecutionResult(0, "", ""));
            }

            var workspace = DelegatingProcessExecutor.StagingPath(request);
            Assert.NotEqual(fixture.Options.RuntimeRoot, workspace);
            var steamapps = Path.Combine(workspace, "steamapps");
            Directory.CreateDirectory(steamapps);
            File.WriteAllText(Path.Combine(steamapps, "appmanifest_258550.acf"),
                "\"AppState\"\n{\n\"buildid\" \"23456\"\n}\n");
            File.WriteAllText(Path.Combine(workspace, "RustDedicated"), "updated Rust");
            return Task.FromResult(new ProcessExecutionResult(0,
                "Downloading 50%\nupdated\nupdated\npassword=hidden\nfinished",
                "warning: retried download\nwarning: retried download"));
        });

        var state = await fixture.ExecuteAsync(mode, executor);
        var operation = state.OperationHistory[^1];
        Assert.Equal(ManualUpdateOperationStatus.Completed, operation.Status);
        Assert.Equal(ManualUpdateWorkflowStatus.WaitingForOperator, state.Status);
        Assert.Equal(
            [ManualUpdateStage.Source, ManualUpdateStage.UpdateRust], state.CompletedStages);
        Assert.IsType<ApplyRustState>(new ManualUpdateContext(state).CurrentState);
        Assert.DoesNotContain(state.OperationHistory, op => op.Type == ManualUpdateOperationType.ApplyRust);
        Assert.Equal(100, operation.Progress);
        Assert.NotEmpty(operation.Logs);
        Assert.Equal(mode, Assert.IsType<PrepareRustResult>(operation.Result).Mode);

        var buildId = mode == ManualUpdatePreparationMode.KeepCurrent ? "12345" : "23456";
        Assert.Equal(buildId, state.RustBuildId);
        var prepared = Assert.IsType<PrepareRustResult>(state.StageResults.PrepareRust);
        Assert.Equal(buildId, prepared.RustBuildId);
        Assert.True(Directory.Exists(prepared.PreparedWorkspaceReference));
        Assert.True(File.Exists(Path.Combine(prepared.PreparedWorkspaceReference, "RustDedicated")));
        Assert.Equal(prepared.PreparedWorkspaceReference, state.PreparedRustWorkspaceReference);
        Assert.Equal(prepared.RustDraft, state.Drafts.Rust);
        Assert.True(await FileReleaseArchiveCache.VerifyAsync(
            prepared.RustDraft.Reference,
            new ReleaseArchive("rust.zip", prepared.RustDraft.Sha256, prepared.RustDraft.SizeBytes),
            CancellationToken.None));

        using (var archive = ZipFile.OpenRead(prepared.RustDraft.Reference))
        {
            Assert.Contains(archive.Entries, entry => entry.FullName == "RustDedicated");
            Assert.DoesNotContain(archive.Entries,
                entry => entry.FullName.StartsWith("steamapps/", StringComparison.Ordinal));
        }

        var dockerRequests = executor.Requests.Where(request => request.FileName == "docker").ToArray();
        Assert.Equal(mode == ManualUpdatePreparationMode.SteamCMD ? 1 : 0, dockerRequests.Length);
        if (mode == ManualUpdatePreparationMode.SteamCMD)
        {
            var request = Assert.Single(dockerRequests);
            Assert.Contains(operation.Logs, line => line == "SteamCMD stdout: updated");
            Assert.Contains(operation.Logs, line => line == "SteamCMD stderr: warning: retried download");
            Assert.Single(operation.Logs, line => line == "SteamCMD stdout: updated");
            Assert.Single(operation.Logs, line => line == "SteamCMD stderr: warning: retried download");
            Assert.DoesNotContain(operation.Logs, line => line.Contains("password=hidden"));
            if (!OperatingSystem.IsWindows())
            {
                Assert.Single(executor.Requests, item => item.FileName == "setfacl");
                var modeBits = File.GetUnixFileMode(prepared.PreparedWorkspaceReference);
                Assert.True(modeBits.HasFlag(UnixFileMode.SetGroup));
                Assert.True(modeBits.HasFlag(UnixFileMode.GroupWrite));
                Assert.True(File.GetUnixFileMode(
                    Path.Combine(prepared.PreparedWorkspaceReference, "RustDedicated"))
                    .HasFlag(UnixFileMode.GroupWrite));
            }
            Assert.Equal("docker", request.FileName);
            Assert.Equal(["compose", "-f", "/tmp/steamcmd-compose.yml", "run", "--rm", "steamcmd"],
                request.Arguments);
            Assert.Equal(prepared.PreparedWorkspaceReference,
                request.EnvironmentVariables!["RUST_SERVER_PATH"]);
        }

        Assert.Equal("unchanged Runtime", File.ReadAllText(fixture.RuntimeMarker));
        var reopened = await fixture.Store.LoadAsync();
        Assert.Equal(state.WorkflowId, reopened.WorkflowId);
        Assert.Equal(prepared.RustDraft, reopened.StageResults.PrepareRust?.RustDraft);
        Assert.Equal(ManualUpdateOperationStatus.Completed, reopened.OperationHistory[^1].Status);
    }

    [Fact]
    public async Task FailedSteamCmdRetainsSourceAndDurableErrorWithoutPreparingDraftOrRuntime()
    {
        using var fixture = new PreparationRoot();
        await fixture.InitializeAsync();
        var executor = new DelegatingProcessExecutor((request, _) =>
            Task.FromResult(request.FileName == "setfacl"
                ? new ProcessExecutionResult(0, "", "")
                : new ProcessExecutionResult(23, "download failed", "ERROR: disk full")));

        var state = await fixture.ExecuteAsync(ManualUpdatePreparationMode.SteamCMD, executor);
        var operation = state.OperationHistory[^1];
        Assert.Equal(ManualUpdateOperationStatus.Failed, operation.Status);
        Assert.True(operation.Error?.Code == "SteamCmdFailed",
            $"Expected SteamCmdFailed; got {operation.Error?.Code}: {operation.Error?.Message}");
        Assert.Equal(ManualUpdateWorkflowStatus.Failed, state.Status);
        Assert.Equal([ManualUpdateStage.Source], state.CompletedStages);
        Assert.IsType<UpdateRustState>(new ManualUpdateContext(state).CurrentState);
        Assert.Null(state.Drafts.Rust);
        Assert.Null(state.StageResults.PrepareRust);
        Assert.Null(operation.Result);
        Assert.Contains(operation.Logs, line => line.Contains("SteamCmdFailed", StringComparison.Ordinal));
        Assert.Contains(operation.Logs, line => line == "SteamCMD stdout: download failed");
        Assert.Contains(operation.Logs, line => line == "SteamCMD stderr: ERROR: disk full");
        Assert.Equal("unchanged Runtime", File.ReadAllText(fixture.RuntimeMarker));
        Assert.Equal("SteamCmdFailed", (await fixture.Store.LoadAsync()).LastError?.Code);
    }

    [Fact]
    public async Task FailedSteamCmdIncludesLateSelfUpdateErrorsAfterVerboseProgress()
    {
        using var fixture = new PreparationRoot();
        await fixture.InitializeAsync();

        var stdout = string.Join("\n",
            Enumerable.Range(0, 120).Select(index => $"Downloading update part {index}")
                .Append("SteamCMD restart requested"));
        var stderr = string.Join("\n",
            Enumerable.Range(0, 120).Select(index => $"SteamCMD diagnostic {index}")
                .Append("password=hidden")
                .Append("ERROR: self-update restart failed"));
        var executor = new DelegatingProcessExecutor((request, _) =>
            Task.FromResult(request.FileName == "setfacl"
                ? new ProcessExecutionResult(0, "", "")
                : new ProcessExecutionResult(8, stdout, stderr)));

        var state = await fixture.ExecuteAsync(ManualUpdatePreparationMode.SteamCMD, executor);
        var operation = state.OperationHistory[^1];

        Assert.Equal(ManualUpdateOperationStatus.Failed, operation.Status);
        Assert.Equal("SteamCmdFailed", operation.Error?.Code);
        Assert.Contains(operation.Logs,
            line => line == "SteamCMD stdout: SteamCMD restart requested");
        Assert.Contains(operation.Logs,
            line => line == "SteamCMD stderr: ERROR: self-update restart failed");
        Assert.Contains(operation.Logs,
            line => line.Contains("earlier diagnostic lines omitted", StringComparison.Ordinal));
        Assert.DoesNotContain(operation.Logs,
            line => line.Contains("password=hidden", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(operation.Logs,
            line => line == "SteamCMD stdout: Downloading update part 0");
        Assert.Equal("unchanged Runtime", File.ReadAllText(fixture.RuntimeMarker));
    }

    [Fact]
    public async Task SteamCmdSelfUpdateRestartRetriesOnceAndCompletes()
    {
        using var fixture = new PreparationRoot();
        await fixture.InitializeAsync();
        var dockerCalls = 0;
        var executor = new DelegatingProcessExecutor((request, _) =>
        {
            if (request.FileName == "setfacl")
            {
                return Task.FromResult(new ProcessExecutionResult(0, "", ""));
            }

            dockerCalls++;
            if (dockerCalls == 1)
            {
                return Task.FromResult(new ProcessExecutionResult(8, "",
                    "steamcmd.sh[7]: Restarting steamcmd by request..."));
            }

            var workspace = DelegatingProcessExecutor.StagingPath(request);
            var steamapps = Path.Combine(workspace, "steamapps");
            Directory.CreateDirectory(steamapps);
            File.WriteAllText(Path.Combine(steamapps, "appmanifest_258550.acf"),
                "\"AppState\"\n{\n\"buildid\" \"45678\"\n}\n");
            File.WriteAllText(Path.Combine(workspace, "RustDedicated"), "updated Rust");
            return Task.FromResult(new ProcessExecutionResult(0, "Update successful", ""));
        });

        var state = await fixture.ExecuteAsync(ManualUpdatePreparationMode.SteamCMD, executor);
        var operation = state.OperationHistory[^1];

        Assert.Equal(2, dockerCalls);
        Assert.Equal(ManualUpdateOperationStatus.Completed, operation.Status);
        Assert.Equal("45678", state.RustBuildId);
        Assert.Contains(operation.Logs,
            line => line.Contains("self-update restart detected; retrying once", StringComparison.Ordinal));
        Assert.Equal("unchanged Runtime", File.ReadAllText(fixture.RuntimeMarker));
    }

    [Fact]
    public async Task SteamCmdSelfUpdateRetryIsBoundedIfRestartFailsAgain()
    {
        using var fixture = new PreparationRoot();
        await fixture.InitializeAsync();
        var dockerCalls = 0;
        var executor = new DelegatingProcessExecutor((request, _) =>
        {
            if (request.FileName == "setfacl")
            {
                return Task.FromResult(new ProcessExecutionResult(0, "", ""));
            }

            dockerCalls++;
            return Task.FromResult(new ProcessExecutionResult(8, "",
                "steamcmd.sh[7]: Restarting steamcmd by request..."));
        });

        var state = await fixture.ExecuteAsync(ManualUpdatePreparationMode.SteamCMD, executor);
        var operation = state.OperationHistory[^1];

        Assert.Equal(2, dockerCalls);
        Assert.Equal(ManualUpdateOperationStatus.Failed, operation.Status);
        Assert.Equal("SteamCmdFailed", operation.Error?.Code);
        Assert.Null(state.Drafts.Rust);
        Assert.Equal("unchanged Runtime", File.ReadAllText(fixture.RuntimeMarker));
    }

    private sealed class PreparationRoot : IDisposable
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(), "prepare-rust-" + Guid.NewGuid().ToString("N"));
        private readonly ManualUpdateWorkflowStateMachine _machine = new();
        private readonly ReleaseApplyFileLayout _layout;

        public ReleaseApplyOptions Options { get; }
        public FileManualUpdateWorkflowStore Store { get; }
        public string RuntimeMarker => Path.Combine(Options.RuntimeRoot, "untouched.txt");

        public PreparationRoot()
        {
            Options = new ReleaseApplyOptions
            {
                Repository = "example/releases",
                RuntimeRoot = Path.Combine(_root, "runtime"),
                WorkspaceRoot = Path.Combine(_root, "workspace"),
                CacheRoot = Path.Combine(_root, "cache"),
                StateRoot = Path.Combine(_root, "state"),
                ProtectedPathsFile = ProtectedPathsTestPolicy.Create(_root)
            };
            Directory.CreateDirectory(Options.RuntimeRoot);
            Directory.CreateDirectory(Options.WorkspaceRoot);
            Directory.CreateDirectory(Options.CacheRoot);
            Directory.CreateDirectory(Options.StateRoot);
            File.WriteAllText(RuntimeMarker, "unchanged Runtime");
            _layout = new ReleaseApplyFileLayout(Options);
            Store = new FileManualUpdateWorkflowStore(Options, _machine);
        }

        public async Task InitializeAsync()
        {
            var directory = Path.Combine(_root, "clean-source");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "RustDedicated"), "clean Rust");
            var archive = _layout.CachedArchive("published-release", "rust.zip");
            Directory.CreateDirectory(Path.GetDirectoryName(archive)!);
            ZipFile.CreateFromDirectory(directory, archive);
            var bytes = await File.ReadAllBytesAsync(archive);
            var package = new ReleasePackage("published-release", "12345", "oxide-1",
                new ReleaseArchive("rust.zip", Convert.ToHexString(SHA256.HashData(bytes)), bytes.Length),
                new ReleaseArchive("oxide.zip", new string('a', 64), 100));
            await new FileReleaseApplyCommitter(Options).CommitAsync(package, Guid.NewGuid());

            await Store.ChangeAsync(snapshot =>
            {
                var id = Guid.NewGuid();
                var source = _machine.StartOperation(_machine.QueueCheckSource(snapshot, id), id);
                source = _machine.AdvanceOperation(
                    source, id, CheckSourceStep.ValidatingAppliedRelease, "verified Release");
                source = _machine.AdvanceOperation(
                    source, id, CheckSourceStep.CheckingCleanArchive, "verified archive");
                return _machine.CompleteOperation(source, id,
                    new CheckSourceResult("published-release", "12345", archive));
            });
        }

        public async Task<ManualUpdateWorkflowSnapshot> ExecuteAsync(
            ManualUpdatePreparationMode mode, DelegatingProcessExecutor executor)
        {
            var queue = new PrepareRustExecutionQueue();
            var orchestrator = new ManualUpdateOrchestrator(
                Store, _machine, new InMemoryOperationStore(TimeProvider.System),
                [queue], TimeProvider.System);
            using var worker = new PrepareRustExecutionWorker(
                queue, orchestrator, Options,
                new RustServerUpdateOptions { SteamCmdComposePath = "/tmp/steamcmd-compose.yml" },
                _layout, new FileReleaseWorkspace(_layout), executor,
                NullLogger<PrepareRustExecutionWorker>.Instance);
            await worker.StartAsync(CancellationToken.None);
            try
            {
                var accepted = await orchestrator.SubmitAsync(
                    ManualUpdateOperationType.PrepareRust, mode);
                Assert.Equal(ManualUpdateSubmissionStatus.Accepted, accepted.Status);

                // Keep test polling out of the short file-lock window while the worker writes
                // multiple durable step transitions (the store itself is unchanged).
                await Task.Delay(250);
                for (var attempt = 0; attempt < 200; attempt++)
                {
                    ManualUpdateWorkflowSnapshot state;
                    try
                    {
                        state = await Store.LoadAsync();
                    }
                    catch (IOException)
                    {
                        await Task.Delay(25);
                        continue;
                    }

                    if (state.OperationHistory[^1].Status is
                        ManualUpdateOperationStatus.Completed or ManualUpdateOperationStatus.Failed)
                    {
                        return state;
                    }

                    await Task.Delay(25);
                }

                throw new TimeoutException("PrepareRust operation did not complete.");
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
}
