using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Domain.ManualUpdate;
using RustServer.Control.Domain.ReleaseApply;
using RustServer.Control.Infrastructure.ManualUpdate;
using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Tests.ManualUpdate;

public sealed class DiscardDraftApiTests
{
    [Fact]
    public async Task DiscardAfterSafeFailureRemovesOnlyCurrentArtifactsAndResetsWorkflow()
    {
        using var root = new Root();
        await root.InitializeAsync();
        using var factory = new ApiFactory(root.Options);
        using var client = factory.CreateClient();
        var store = factory.Services.GetRequiredService<IManualUpdateWorkflowStore>();
        await root.SeedAsync(store, applied: false);
        var before = await store.LoadAsync();
        var installed = File.ReadAllText(root.Installed);

        using var response = await client.PostAsync("/api/releases/management/discard", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var state = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        var newId = state["workflowId"]!.GetValue<Guid>();
        Assert.NotEqual(before.WorkflowId, newId);
        Assert.Equal("Idle", state["status"]!.GetValue<string>());
        Assert.Equal("Source", state["currentStage"]!.GetValue<string>());
        Assert.Empty(state["operationHistory"]!.AsArray());
        Assert.False(Directory.Exists(root.Workspace));
        Assert.False(Directory.Exists(root.DraftDirectory));
        Assert.True(File.Exists(root.CachedSource));
        Assert.True(File.Exists(root.OtherWorkspace));
        Assert.True(File.Exists(root.OtherDraft));
        Assert.Equal("untouched", File.ReadAllText(root.RuntimeMarker));
        Assert.Equal(installed, File.ReadAllText(root.Installed));
        Assert.Equal(newId, (await root.NewStore().LoadAsync()).WorkflowId);

        using var again = await client.PostAsync("/api/releases/management/discard", null);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.True(File.Exists(root.CachedSource));
    }

    [Fact]
    public async Task DiscardAfterRuntimeApplyReturnsConflictWithoutDeletingArtifacts()
    {
        using var root = new Root();
        await root.InitializeAsync();
        using var factory = new ApiFactory(root.Options);
        using var client = factory.CreateClient();
        var store = factory.Services.GetRequiredService<IManualUpdateWorkflowStore>();
        await root.SeedAsync(store, applied: true);
        var before = await store.LoadAsync();
        var installed = File.ReadAllText(root.Installed);

        using var response = await client.PostAsync("/api/releases/management/discard", null);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("Release Apply", await response.Content.ReadAsStringAsync());
        Assert.Equal(before.WorkflowId, (await store.LoadAsync()).WorkflowId);
        Assert.True(Directory.Exists(root.Workspace));
        Assert.True(File.Exists(root.Draft));
        Assert.True(File.Exists(root.CachedSource));
        Assert.Equal("untouched", File.ReadAllText(root.RuntimeMarker));
        Assert.Equal(installed, File.ReadAllText(root.Installed));
    }

    private sealed class ApiFactory(ReleaseApplyOptions options) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Production);
            builder.ConfigureTestServices(services => services.AddSingleton(options));
        }
    }

    private sealed class Root : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "discard-" + Guid.NewGuid().ToString("N"));
        private readonly Guid _prepareId = Guid.NewGuid();
        private readonly Guid _otherId = Guid.NewGuid();
        public ReleaseApplyOptions Options { get; }
        public string CachedSource { get; }
        public string Workspace { get; }
        public string DraftDirectory { get; }
        public string Draft => Path.Combine(DraftDirectory, "rust.zip");
        public string Installed => Path.Combine(Options.StateRoot, "installed-release.json");
        public string RuntimeMarker => Path.Combine(Options.RuntimeRoot, "marker.txt");
        public string OtherWorkspace { get; }
        public string OtherDraft { get; }

        public Root()
        {
            Options = new ReleaseApplyOptions
            {
                Repository = "example/releases",
                RuntimeRoot = Path.Combine(_root, "runtime"),
                CacheRoot = Path.Combine(_root, "cache"),
                WorkspaceRoot = Path.Combine(_root, "workspace"),
                StateRoot = Path.Combine(_root, "state"),
                ProtectedPathsFile = ProtectedPathsTestPolicy.Create(_root)
            };
            var layout = new ReleaseApplyFileLayout(Options);
            CachedSource = layout.CachedArchive("published", "rust.zip");
            Workspace = layout.AttemptDirectory(_prepareId);
            DraftDirectory = Path.Combine(Options.CacheRoot, "manual-update-drafts", _prepareId.ToString("N"));
            OtherWorkspace = Path.Combine(layout.RustWorkspace(_otherId), "other.txt");
            OtherDraft = Path.Combine(Options.CacheRoot, "manual-update-drafts", _otherId.ToString("N"), "rust.zip");
        }

        public FileManualUpdateWorkflowStore NewStore() =>
            new(Options, new ManualUpdateWorkflowStateMachine());

        public async Task InitializeAsync()
        {
            foreach (var dir in new[] {
                Options.RuntimeRoot, Options.WorkspaceRoot, Options.CacheRoot, Options.StateRoot,
                Path.GetDirectoryName(CachedSource)!, Path.Combine(Workspace, "rust"),
                DraftDirectory, Path.GetDirectoryName(OtherWorkspace)!,
                Path.GetDirectoryName(OtherDraft)! })
                Directory.CreateDirectory(dir);
            File.WriteAllText(RuntimeMarker, "untouched");
            File.WriteAllText(CachedSource, "original published source");
            File.WriteAllText(Path.Combine(Workspace, "rust", "RustDedicated"), "prepared Rust");
            File.WriteAllText(OtherWorkspace, "foreign workspace");
            File.WriteAllText(OtherDraft, "foreign draft");
            ZipFile.CreateFromDirectory(Path.Combine(Workspace, "rust"), Draft);
            await new FileReleaseApplyCommitter(Options).CommitAsync(
                new ReleasePackage("published", "12345", "oxide-v",
                    new ReleaseArchive("rust.zip", new string('a', 64), 100),
                    new ReleaseArchive("oxide.zip", new string('b', 64), 200)), Guid.NewGuid());
        }

        public async Task SeedAsync(IManualUpdateWorkflowStore store, bool applied)
        {
            var machine = new ManualUpdateWorkflowStateMachine();
            var bytes = await File.ReadAllBytesAsync(Draft);
            var metadata = new ManualUpdateDraftArtifact(Draft,
                Convert.ToHexString(SHA256.HashData(bytes)), bytes.Length);

            await store.ChangeAsync(state =>
            {
                var sourceId = Guid.NewGuid();
                state = machine.StartOperation(machine.QueueCheckSource(state, sourceId), sourceId);
                state = machine.AdvanceOperation(state, sourceId, CheckSourceStep.ValidatingAppliedRelease, "Source");
                state = machine.AdvanceOperation(state, sourceId, CheckSourceStep.CheckingCleanArchive, "Archive");
                state = machine.CompleteOperation(state, sourceId,
                    new CheckSourceResult("published", "12345", CachedSource));

                state = machine.StartOperation(machine.QueuePrepareRust(
                    state, _prepareId, ManualUpdatePreparationMode.KeepCurrent), _prepareId);
                state = machine.AdvanceOperation(state, _prepareId, PrepareRustStep.Validating, "Validate");
                state = machine.AdvanceOperation(state, _prepareId, PrepareRustStep.RestoringWorkspace, "Restore");
                state = machine.AdvanceOperation(state, _prepareId, PrepareRustStep.ReusingCurrentRust, "Reuse");
                state = machine.AdvanceOperation(state, _prepareId, PrepareRustStep.CreatingRustDraft, "Draft");
                state = machine.AdvanceOperation(state, _prepareId, PrepareRustStep.Verifying, "Verify");
                state = machine.CompleteOperation(state, _prepareId,
                    new PrepareRustResult(ManualUpdatePreparationMode.KeepCurrent,
                        "12345", Path.Combine(Workspace, "rust"), metadata));

                var applyId = Guid.NewGuid();
                state = machine.StartOperation(machine.QueueApplyRust(state, applyId), applyId);
                state = machine.AdvanceOperation(state, applyId,
                    ApplyRustStep.ValidatingStoppedRuntime, "Stopped");
                if (!applied)
                    return machine.FailOperation(state, applyId,
                        new ManualUpdateError("ServerMustBeStopped", "Server running"), false);
                state = machine.AdvanceOperation(state, applyId,
                    ApplyRustStep.ApplyingWorkspaceToRuntime, "Applying");
                state = machine.AdvanceOperation(state, applyId, ApplyRustStep.VerifyingBuild, "Verified");
                return machine.CompleteOperation(state, applyId, new ApplyRustResult("12345"));
            });
        }

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
    }
}
