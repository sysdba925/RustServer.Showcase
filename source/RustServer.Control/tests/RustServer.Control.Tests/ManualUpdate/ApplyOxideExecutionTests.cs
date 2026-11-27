using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using OxideApi = RustServer.Control.Api.Releases.ManualUpdate;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Application.ManualUpdate.States;
using RustServer.Control.Application.Servers;
using RustServer.Control.Domain.ManualUpdate;
using RustServer.Control.Domain.ReleaseApply;
using RustServer.Control.Domain.Servers;
using RustServer.Control.Infrastructure.ManualUpdate;
using RustServer.Control.Infrastructure.Operations;
using RustServer.Control.Infrastructure.ReleaseApply;
using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Tests.ManualUpdate;

public sealed class ApplyOxideExecutionTests
{
    [Fact]
    public async Task AppliesSelectedOxideAndRetainsVerifiedOriginalDraftWithoutTouchingUserData()
    {
        using var fixture = new Fixture();
        await fixture.PrepareAsync();
        var preserved = new[]
        {
            Path.Combine(fixture.Options.RuntimeRoot, "server", "identity", "world.sav"),
            Path.Combine(fixture.Options.RuntimeRoot, "oxide", "plugins", "Plugin.cs"),
            Path.Combine(fixture.Options.RuntimeRoot, "oxide", "config", "plugin.json"),
            Path.Combine(fixture.Options.RuntimeRoot, "cfg", "server.cfg")
        };
        foreach (var path in preserved)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "keep user data");
        }

        var state = await fixture.ExecuteAsync(isRunning: false);
        var operation = state.OperationHistory[^1];
        Assert.Equal(ManualUpdateOperationStatus.Completed, operation.Status);
        Assert.Equal(100, operation.Progress);
        Assert.Equal([ManualUpdateStage.Source, ManualUpdateStage.UpdateRust,
            ManualUpdateStage.ApplyRust, ManualUpdateStage.Oxide], state.CompletedStages);
        Assert.IsType<CreateReleaseState>(new ManualUpdateContext(state).CurrentState);
        Assert.Equal(ManualUpdateWorkflowStatus.WaitingForOperator, state.Status);
        Assert.Equal("2.0.7839", state.OxideVersionId);
        Assert.Equal("2.0.7839", Assert.IsType<ApplyOxideResult>(operation.Result).OxideVersionId);

        var draft = Assert.IsType<ApplyOxideResult>(operation.Result).OxideDraft;
        Assert.Equal(draft, state.Drafts.Oxide);
        Assert.Equal(draft, state.StageResults.ApplyOxide?.OxideDraft);
        Assert.Equal(fixture.SourceZipBytes, await File.ReadAllBytesAsync(draft.Reference));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(fixture.SourceZipBytes)), draft.Sha256);
        Assert.Equal(fixture.SourceZipBytes.Length, draft.SizeBytes);
        Assert.True(await FileReleaseArchiveCache.VerifyAsync(draft.Reference,
            new ReleaseArchive("oxide.zip", draft.Sha256, draft.SizeBytes), CancellationToken.None));
        Assert.Equal("new oxide", File.ReadAllText(
            Path.Combine(fixture.Options.RuntimeRoot, "RustDedicated_Data", "Managed", "Oxide.Core.dll")));
        foreach (var path in preserved)
        {
            Assert.Equal("keep user data", File.ReadAllText(path));
        }

        Assert.Equal("rust draft unchanged", File.ReadAllText(fixture.RustDraftPath));
        Assert.Equal(2, fixture.HttpRequests.Count);
        Assert.Contains(fixture.HttpRequests, uri => uri.Host == "api.example.test");
        Assert.Contains(fixture.HttpRequests, uri => uri.Host == "download.example.test");
        Assert.Equal(ManualUpdateOperationStatus.Completed, (await fixture.Store.LoadAsync())
            .OperationHistory[^1].Status);
    }

    [Fact]
    public async Task RunningServerPreventsOxideApplicationWithoutRuntimeMutation()
    {
        using var fixture = new Fixture();
        await fixture.PrepareAsync();
        var target = Path.Combine(fixture.Options.RuntimeRoot,
            "RustDedicated_Data", "Managed", "Oxide.Core.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, "old oxide");

        var state = await fixture.ExecuteAsync(isRunning: true);
        var operation = state.OperationHistory[^1];

        Assert.Equal(ManualUpdateOperationStatus.Failed, operation.Status);
        Assert.Equal("ServerMustBeStopped", operation.Error?.Code);
        Assert.False(operation.RequiresReconciliation);
        Assert.Equal("old oxide", File.ReadAllText(target));
        Assert.Equal([ManualUpdateStage.Source, ManualUpdateStage.UpdateRust,
            ManualUpdateStage.ApplyRust], state.CompletedStages);
        Assert.IsType<OxideState>(new ManualUpdateContext(state).CurrentState);
        Assert.Null(state.StageResults.ApplyOxide);
        Assert.Null(state.Drafts.Oxide);
        Assert.Equal("rust draft unchanged", File.ReadAllText(fixture.RustDraftPath));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(), "apply-oxide-" + Guid.NewGuid().ToString("N"));
        private readonly ManualUpdateWorkflowStateMachine _machine = new();
        private readonly ReleaseApplyFileLayout _layout;
        private byte[] _sourceZipBytes = [];
        public ReleaseApplyOptions Options { get; }
        public FileManualUpdateWorkflowStore Store { get; }
        public byte[] SourceZipBytes => _sourceZipBytes;
        public List<Uri> HttpRequests { get; } = [];
        public string RustDraftPath => Path.Combine(_root, "rust-draft.txt");

        public Fixture()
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
            foreach (var dir in new[]
                { Options.RuntimeRoot, Options.WorkspaceRoot, Options.CacheRoot, Options.StateRoot })
            {
                Directory.CreateDirectory(dir);
            }

            _layout = new ReleaseApplyFileLayout(Options);
            Store = new FileManualUpdateWorkflowStore(Options, _machine);
        }

        public async Task PrepareAsync()
        {
            var source = Path.Combine(_root, "oxide-source", "RustDedicated_Data", "Managed");
            Directory.CreateDirectory(source);
            File.WriteAllText(Path.Combine(source, "Oxide.Core.dll"), "new oxide");
            var zipPath = Path.Combine(_root, "oxide-original.zip");
            ZipFile.CreateFromDirectory(Path.Combine(_root, "oxide-source"), zipPath);
            _sourceZipBytes = await File.ReadAllBytesAsync(zipPath);
            File.WriteAllText(RustDraftPath, "rust draft unchanged");

            await Store.ChangeAsync(state =>
            {
                var sourceId = Guid.NewGuid();
                state = _machine.StartOperation(_machine.QueueCheckSource(state, sourceId), sourceId);
                state = _machine.AdvanceOperation(state, sourceId,
                    CheckSourceStep.ValidatingAppliedRelease, "Source");
                state = _machine.AdvanceOperation(state, sourceId,
                    CheckSourceStep.CheckingCleanArchive, "Archive");
                state = _machine.CompleteOperation(state, sourceId,
                    new CheckSourceResult("published", "1234", Path.Combine(_root, "source.zip")));

                var prepareId = Guid.NewGuid();
                state = _machine.StartOperation(_machine.QueuePrepareRust(
                    state, prepareId, ManualUpdatePreparationMode.SteamCMD), prepareId);
                state = _machine.AdvanceOperation(state, prepareId, PrepareRustStep.Validating, "Validating");
                state = _machine.AdvanceOperation(state, prepareId, PrepareRustStep.RestoringWorkspace, "Restoring");
                state = _machine.AdvanceOperation(state, prepareId,
                    PrepareRustStep.UpdatingWithSteamCMD, "Updating");
                state = _machine.AdvanceOperation(state, prepareId,
                    PrepareRustStep.CreatingRustDraft, "Draft");
                state = _machine.AdvanceOperation(state, prepareId, PrepareRustStep.Verifying, "Verifying");
                state = _machine.CompleteOperation(state, prepareId,
                    new PrepareRustResult(ManualUpdatePreparationMode.SteamCMD, "2345",
                        _layout.RustWorkspace(prepareId),
                        new ManualUpdateDraftArtifact(RustDraftPath, new string('A', 64), 20)));

                var rustId = Guid.NewGuid();
                state = _machine.StartOperation(_machine.QueueApplyRust(state, rustId), rustId);
                state = _machine.AdvanceOperation(state, rustId,
                    ApplyRustStep.ValidatingStoppedRuntime, "Stopped");
                state = _machine.AdvanceOperation(state, rustId,
                    ApplyRustStep.ApplyingWorkspaceToRuntime, "Applied");
                state = _machine.AdvanceOperation(state, rustId,
                    ApplyRustStep.VerifyingBuild, "Verified");
                return _machine.CompleteOperation(state, rustId, new ApplyRustResult("2345"));
            });
        }

        public async Task<ManualUpdateWorkflowSnapshot> ExecuteAsync(bool isRunning)
        {
            const string tag = "2.0.7839";
            var digest = Convert.ToHexString(SHA256.HashData(_sourceZipBytes));
            var metadata = $$"""
                [
                    {
                        "id": 83, "tag_name": "{{tag}}", "name": "Oxide {{tag}}",
                        "body": "Rust update (2635.289.1)",
                        "published_at": "2026-10-22T18:02:00Z",
                        "html_url": "https://example.test/releases/tag/{{tag}}",
                        "draft": false, "prerelease": false,
                        "assets": [{
                            "name": "Oxide.Rust-linux.zip",
                            "browser_download_url": "https://download.example.test/oxide/{{tag}}.zip",
                            "size": {{_sourceZipBytes.Length}},
                            "digest": "sha256:{{digest}}"
                        }]
                    }
                ]
                """;
            var httpHandler = new FakeHttp(metadata, _sourceZipBytes, HttpRequests);
            using var client = new HttpClient(httpHandler) { Timeout = Timeout.InfiniteTimeSpan };
            var oxideOptions = new OxideUpdateOptions
            {
                ReleasesApiUrl = "https://api.example.test/releases",
                LinuxAssetName = "Oxide.Rust-linux.zip",
                MaxVersions = 20,
                RequestTimeoutSeconds = 5,
                DownloadTimeoutSeconds = 15
            };
            var queue = new ApplyOxideExecutionQueue();
            var orchestrator = new ManualUpdateOrchestrator(
                Store, _machine, new InMemoryOperationStore(TimeProvider.System),
                [queue], TimeProvider.System);
            using var worker = new OxideApi.ApplyOxideExecutionWorker(
                queue, orchestrator, new OxideApi.OxideReleaseVersionsService(client, oxideOptions),
                client, oxideOptions, Options, new FileReleaseWorkspace(_layout),
                new FixedServer(isRunning), new ServerMutationLock(),
                new OxideRuntimeApplier(Options),
                NullLogger<OxideApi.ApplyOxideExecutionWorker>.Instance);
            await worker.StartAsync(CancellationToken.None);
            try
            {
                var submitted = await orchestrator.SubmitAsync(
                    ManualUpdateOperationType.ApplyOxide, oxideVersionId: tag);
                Assert.Equal(ManualUpdateSubmissionStatus.Accepted, submitted.Status);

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

                throw new TimeoutException("ApplyOxide did not complete.");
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

    private sealed class FakeHttp(string metadata, byte[] zip, List<Uri> requests) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            requests.Add(request.RequestUri!);
            var isMetadata = request.RequestUri!.Host == "api.example.test";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = isMetadata
                    ? new StringContent(metadata, Encoding.UTF8, "application/json")
                    : new ByteArrayContent(zip)
            });
        }
    }

    private sealed class FixedServer(bool running) : IServerControl
    {
        public Task<ServerStatus> GetStatusAsync(CancellationToken token = default) =>
            Task.FromResult(new ServerStatus(running, false));
        public Task<ServerStatus> StartAsync(CancellationToken token = default) =>
            throw new InvalidOperationException("Must not start Rust.");
        public Task<ServerStatus> StopAsync(CancellationToken token = default) =>
            throw new InvalidOperationException("Must not stop Rust.");
        public Task<ServerStatus> RestartAsync(CancellationToken token = default) =>
            throw new InvalidOperationException("Must not restart Rust.");
    }
}
