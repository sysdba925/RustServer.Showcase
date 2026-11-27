using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using ApiUpdate = RustServer.Control.Api.Releases.ManualUpdate;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Application.ManualUpdate.States;
using RustServer.Control.Domain.ManualUpdate;
using RustServer.Control.Domain.ReleaseApply;
using RustServer.Control.Infrastructure.ManualUpdate;
using RustServer.Control.Infrastructure.Operations;
using RustServer.Control.Infrastructure.ReleaseApply;
using RustServer.Control.Infrastructure.Servers;
using Update = RustServer.Control.Domain.ManualUpdate;

namespace RustServer.Control.Tests.ManualUpdate;

public sealed class PublishReleaseExecutionTests
{
    [Fact]
    public async Task PublishesExactPairAndInstallsItWithoutResettingCompletedWorkflow()
    {
        using var fixture = new Fixture(failSecondUpload: false);
        await fixture.SetupAsync();
        var original = await fixture.Store.LoadAsync();
        var installedBefore = fixture.ReadInstalled();

        var state = await fixture.RunAsync();
        var current = fixture.ReadInstalled();
        var op = state.OperationHistory[^1];

        Assert.Equal(Update.ManualUpdateOperationStatus.Completed, op.Status);
        Assert.Equal(Update.ManualUpdateWorkflowStatus.Completed, state.Status);
        Assert.Contains(Update.ManualUpdateStage.CreateRelease, state.CompletedStages);
        Assert.IsType<CreateReleaseState>(new ManualUpdateContext(state).CurrentState);
        var tag = Assert.IsType<PublishReleaseResult>(op.Result).ReleaseId;
        Assert.Contains("rust-2345-oxide-2.0.7839-", tag, StringComparison.Ordinal);
        Assert.Equal(tag, state.StageResults.PublishRelease?.ReleaseId);
        Assert.Equal(tag, current.Release.ReleaseId);
        Assert.Equal("2345", current.Release.RustBuildId);
        Assert.Equal("2.0.7839", current.Release.OxideVersion);
        Assert.Equal(installedBefore.ManualUpdateResetEpoch, current.ManualUpdateResetEpoch);
        Assert.Equal(original.WorkflowId, (await fixture.Store.LoadAsync()).WorkflowId);
        Assert.Equal(3, fixture.GitHub.Assets.Count);
        Assert.Equal(["rust.zip", "oxide.zip", "manifest.json"],
            fixture.GitHub.Assets.Keys.OrderBy(x => x, StringComparer.Ordinal).OrderBy(x => x is "rust.zip" ? 0 : x is "oxide.zip" ? 1 : 2).ToArray());
        Assert.Equal(fixture.RustBytes, fixture.GitHub.Assets["rust.zip"]);
        Assert.Equal(fixture.OxideBytes, fixture.GitHub.Assets["oxide.zip"]);

        using var manifest = JsonDocument.Parse(fixture.GitHub.Assets["manifest.json"]);
        var data = manifest.RootElement;
        Assert.Equal(1, data.GetProperty("FormatVersion").GetInt32());
        Assert.Equal(tag, data.GetProperty("ReleaseId").GetString());
        Assert.Equal(258550, data.GetProperty("Rust").GetProperty("SteamAppId").GetInt32());
        Assert.Equal("2345", data.GetProperty("Rust").GetProperty("BuildId").GetString());
        Assert.Equal("2.0.7839", data.GetProperty("Oxide").GetProperty("Version").GetString());
        Assert.Equal("rust.zip", data.GetProperty("Rust").GetProperty("Archive").GetProperty("FileName").GetString());
        Assert.Equal("oxide.zip", data.GetProperty("Oxide").GetProperty("Archive").GetProperty("FileName").GetString());
        Assert.Equal(Convert.ToHexString(SHA256.HashData(fixture.RustBytes)),
            data.GetProperty("Rust").GetProperty("Archive").GetProperty("Sha256").GetString());
        Assert.Equal(Convert.ToHexString(SHA256.HashData(fixture.OxideBytes)),
            data.GetProperty("Oxide").GetProperty("Archive").GetProperty("Sha256").GetString());
        Assert.False(Directory.Exists(fixture.RustWorkspaceParent));
        Assert.False(Directory.Exists(fixture.OxideWorkspaceParent));
        Assert.True(File.Exists(fixture.RustDraft));
        Assert.True(File.Exists(fixture.OxideDraft));
        Assert.Equal("saved data", File.ReadAllText(fixture.UserData));
        Assert.Single(fixture.GitHub.CreateRequests);
        Assert.True(fixture.GitHub.VerificationReads >= 3);
    }

    [Fact]
    public async Task PartialUploadFailsWithReconciliationAndPreservesDraftsAndInstalledPair()
    {
        using var fixture = new Fixture(failSecondUpload: true);
        await fixture.SetupAsync();
        var before = fixture.ReadInstalled();
        var state = await fixture.RunAsync();
        var op = state.OperationHistory[^1];

        Assert.Equal(Update.ManualUpdateOperationStatus.Failed, op.Status);
        Assert.True(op.RequiresReconciliation);
        Assert.Equal("PublicationRequiresReconciliation", op.Error?.Code);
        Assert.Contains("partially published", op.Error!.Message);
        Assert.DoesNotContain(Update.ManualUpdateStage.CreateRelease, state.CompletedStages);
        Assert.Null(state.StageResults.PublishRelease);
        Assert.Equal(before.Release.ReleaseId, fixture.ReadInstalled().Release.ReleaseId);
        Assert.Equal(before.ManualUpdateResetEpoch, fixture.ReadInstalled().ManualUpdateResetEpoch);
        Assert.True(File.Exists(fixture.RustDraft));
        Assert.True(File.Exists(fixture.OxideDraft));
        Assert.True(Directory.Exists(fixture.RustWorkspaceParent));
        Assert.True(Directory.Exists(fixture.OxideWorkspaceParent));
        Assert.Single(fixture.GitHub.CreateRequests);
        Assert.Single(fixture.GitHub.Assets);
        Assert.Equal("saved data", File.ReadAllText(fixture.UserData));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "publish-" + Guid.NewGuid().ToString("N"));
        private readonly Guid _prepare = Guid.NewGuid();
        private readonly Guid _oxide = Guid.NewGuid();
        private readonly ManualUpdateWorkflowStateMachine _machine = new();
        private readonly ReleaseApplyFileLayout _layout;
        public ReleaseApplyOptions Options { get; }
        public FileManualUpdateWorkflowStore Store { get; }
        public FakeGitHub GitHub { get; }

        public byte[] RustBytes { get; private set; } = [];
        public byte[] OxideBytes { get; private set; } = [];
        public string RustWorkspaceParent => _layout.AttemptDirectory(_prepare);
        public string OxideWorkspaceParent => _layout.AttemptDirectory(_oxide);
        public string RustDraft => Path.Combine(Options.CacheRoot, "manual-update-drafts", _prepare.ToString("N"), "rust.zip");
        public string OxideDraft => Path.Combine(Options.CacheRoot, "manual-update-drafts", _oxide.ToString("N"), "oxide.zip");
        public string UserData => Path.Combine(Options.RuntimeRoot, "oxide", "plugins", "myplugin.cs");

        public Fixture(bool failSecondUpload)
        {
            GitHub = new FakeGitHub(failSecondUpload);
            Options = new ReleaseApplyOptions
            {
                Repository = "example/releases",
                TokenFile = Path.Combine(_root, "github-token"),
                RuntimeRoot = Path.Combine(_root, "runtime"),
                WorkspaceRoot = Path.Combine(_root, "workspaces"),
                CacheRoot = Path.Combine(_root, "cache"),
                StateRoot = Path.Combine(_root, "state"),
                ProtectedPathsFile = ProtectedPathsTestPolicy.Create(_root)
            };
            _layout = new ReleaseApplyFileLayout(Options);
            Store = new FileManualUpdateWorkflowStore(Options, _machine);
        }

        public async Task SetupAsync()
        {
            foreach (var dir in new[] { Options.RuntimeRoot, Options.WorkspaceRoot,
                         Options.CacheRoot, Options.StateRoot, _layout.RustWorkspace(_prepare),
                         _layout.OxideWorkspace(_oxide),
                         Path.GetDirectoryName(RustDraft)!, Path.GetDirectoryName(OxideDraft)! })
                Directory.CreateDirectory(dir);
            File.WriteAllText(Options.TokenFile, "fake-github-token");
            var rustRoot = _layout.RustWorkspace(_prepare);
            var oxideRoot = _layout.OxideWorkspace(_oxide);
            File.WriteAllText(Path.Combine(rustRoot, "RustDedicated"), "rust game");
            File.WriteAllText(Path.Combine(oxideRoot, "Oxide.Core.dll"), "oxide binaries");
            File.WriteAllText(Path.Combine(Options.RuntimeRoot, "RustDedicated"), "rust game");
            File.WriteAllText(Path.Combine(Options.RuntimeRoot, "Oxide.Core.dll"), "oxide binaries");
            Directory.CreateDirectory(Path.GetDirectoryName(UserData)!);
            File.WriteAllText(UserData, "saved data");
            ZipFile.CreateFromDirectory(rustRoot, RustDraft);
            ZipFile.CreateFromDirectory(oxideRoot, OxideDraft);
            RustBytes = await File.ReadAllBytesAsync(RustDraft);
            OxideBytes = await File.ReadAllBytesAsync(OxideDraft);
            var source = new ReleasePackage("original", "1234", "old-oxide",
                new ReleaseArchive("rust.zip", new string('a', 64), 99),
                new ReleaseArchive("oxide.zip", new string('b', 64), 99));
            await new FileReleaseApplyCommitter(Options).CommitAsync(source, Guid.NewGuid());

            await Store.ChangeAsync(state =>
            {
                var check = Guid.NewGuid();
                state = _machine.StartOperation(_machine.QueueCheckSource(state, check), check);
                state = _machine.AdvanceOperation(state, check, CheckSourceStep.ValidatingAppliedRelease, "source");
                state = _machine.AdvanceOperation(state, check, CheckSourceStep.CheckingCleanArchive, "archive");
                state = _machine.CompleteOperation(state, check,
                    new CheckSourceResult("original", "1234", Path.Combine(_root, "source.zip")));

                state = _machine.StartOperation(_machine.QueuePrepareRust(
                    state, _prepare, ManualUpdatePreparationMode.SteamCMD), _prepare);
                state = _machine.AdvanceOperation(state, _prepare, PrepareRustStep.Validating, "validating");
                state = _machine.AdvanceOperation(state, _prepare, PrepareRustStep.RestoringWorkspace, "restore");
                state = _machine.AdvanceOperation(state, _prepare, PrepareRustStep.UpdatingWithSteamCMD, "update");
                state = _machine.AdvanceOperation(state, _prepare, PrepareRustStep.CreatingRustDraft, "draft");
                state = _machine.AdvanceOperation(state, _prepare, PrepareRustStep.Verifying, "verify");
                state = _machine.CompleteOperation(state, _prepare,
                    new PrepareRustResult(ManualUpdatePreparationMode.SteamCMD, "2345",
                        rustRoot, new ManualUpdateDraftArtifact(RustDraft,
                            Convert.ToHexString(SHA256.HashData(RustBytes)), RustBytes.Length)));

                var apply = Guid.NewGuid();
                state = _machine.StartOperation(_machine.QueueApplyRust(state, apply), apply);
                state = _machine.AdvanceOperation(state, apply, ApplyRustStep.ValidatingStoppedRuntime, "stopped");
                state = _machine.AdvanceOperation(state, apply, ApplyRustStep.ApplyingWorkspaceToRuntime, "apply");
                state = _machine.AdvanceOperation(state, apply, ApplyRustStep.VerifyingBuild, "verify");
                state = _machine.CompleteOperation(state, apply, new ApplyRustResult("2345"));

                state = _machine.StartOperation(_machine.QueueApplyOxide(
                    state, _oxide, "2.0.7839"), _oxide);
                state = _machine.AdvanceOperation(state, _oxide, ApplyOxideStep.Validating, "validate");
                state = _machine.AdvanceOperation(state, _oxide, ApplyOxideStep.Downloading, "download");
                state = _machine.AdvanceOperation(state, _oxide, ApplyOxideStep.Extracting, "extract");
                state = _machine.AdvanceOperation(state, _oxide, ApplyOxideStep.ApplyingToRuntime, "apply");
                state = _machine.AdvanceOperation(state, _oxide,
                    ApplyOxideStep.VerifyingAndRetainingArchive, "verify");
                return _machine.CompleteOperation(state, _oxide,
                    new ApplyOxideResult("2.0.7839", new ManualUpdateDraftArtifact(OxideDraft,
                        Convert.ToHexString(SHA256.HashData(OxideBytes)), OxideBytes.Length)));
            });
        }

        public FileReleaseApplyCommitter.InstalledRelease ReadInstalled() =>
            JsonSerializer.Deserialize<FileReleaseApplyCommitter.InstalledRelease>(
                File.ReadAllText(Path.Combine(Options.StateRoot, "installed-release.json")))!;

        public async Task<ManualUpdateWorkflowSnapshot> RunAsync()
        {
            using var client = new HttpClient(GitHub) { BaseAddress = new Uri("https://api.github.com/") };
            var options = new OxideUpdateOptions
            {
                ReleasesApiUrl = "https://oxide.example.test/releases",
                LinuxAssetName = "Oxide.Rust-linux.zip",
                RequestTimeoutSeconds = 5, DownloadTimeoutSeconds = 10, MaxVersions = 20
            };
            var queue = new PublishReleaseExecutionQueue();
            var orchestrator = new ManualUpdateOrchestrator(
                Store, _machine, new InMemoryOperationStore(TimeProvider.System),
                [queue], TimeProvider.System);
            using var worker = new ApiUpdate.PublishReleaseExecutionWorker(
                queue, orchestrator, Options, _layout,
                new GitHubReleaseRemoteStorage(client, Options),
                new GitHubReleasePublisher(client, Options),
                new ApiUpdate.OxideReleaseVersionsService(client, options),
                NullLogger<ApiUpdate.PublishReleaseExecutionWorker>.Instance);
            await worker.StartAsync(CancellationToken.None);
            try
            {
                var submission = await orchestrator.SubmitAsync(Update.ManualUpdateOperationType.PublishRelease);
                Assert.Equal(ManualUpdateSubmissionStatus.Accepted, submission.Status);
                for (var i = 0; i < 200; i++)
                {
                    var state = await Store.LoadAsync();
                    if (state.OperationHistory[^1].Status is
                        Update.ManualUpdateOperationStatus.Completed or Update.ManualUpdateOperationStatus.Failed)
                    {
                        return state;
                    }

                    await Task.Delay(25);
                }

                throw new TimeoutException("PublishRelease did not finish.");
            }
            finally
            {
                await worker.StopAsync(CancellationToken.None);
            }
        }

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class FakeGitHub(bool failSecondUpload) : HttpMessageHandler
    {
        private bool _created;
        public Dictionary<string, byte[]> Assets { get; } = new(StringComparer.Ordinal);
        public List<string> CreateRequests { get; } = [];
        public int VerificationReads { get; private set; }
        private string _tag = "";

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "oxide.example.test")
                return Json("[]");

            if (uri.Host == "uploads.github.com")
            {
                var name = Uri.UnescapeDataString(uri.Query.TrimStart('?').Split('=')[1]);
                if (failSecondUpload && name == "oxide.zip")
                    return new HttpResponseMessage(HttpStatusCode.InternalServerError);
                Assets[name] = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
                return Json(JsonSerializer.Serialize(new
                {
                    id = 1000 + Assets.Count, name, size = Assets[name].Length
                }), HttpStatusCode.Created);
            }

            if (request.Method == HttpMethod.Get && uri.AbsolutePath.Contains("/releases/tags/"))
            {
                if (!_created) return new HttpResponseMessage(HttpStatusCode.NotFound);
                VerificationReads++;
                return Json(JsonSerializer.Serialize(new
                {
                    tag_name = _tag, name = "new published pair", draft = false, prerelease = false,
                    assets = Assets.Keys.Select((name, index) => new
                    {
                        id = index + 1, name, size = Assets[name].Length
                    }).ToArray()
                }));
            }

            if (request.Method == HttpMethod.Post && uri.AbsolutePath.EndsWith("/releases"))
            {
                var text = await request.Content!.ReadAsStringAsync(cancellationToken);
                CreateRequests.Add(text);
                _tag = JsonDocument.Parse(text).RootElement.GetProperty("tag_name").GetString()!;
                _created = true;
                return Json(JsonSerializer.Serialize(new
                {
                    id = 101, tag_name = _tag,
                    upload_url = "https://uploads.github.com/repos/example/releases/releases/101/assets{?name,label}",
                    published_at = "2026-11-04T20:00:00Z"
                }), HttpStatusCode.Created);
            }

            if (uri.AbsolutePath.Contains("/releases/assets/"))
            {
                VerificationReads++;
                var id = int.Parse(uri.Segments[^1]);
                var name = Assets.Keys.ElementAt(id - 1);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(Assets[name])
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
