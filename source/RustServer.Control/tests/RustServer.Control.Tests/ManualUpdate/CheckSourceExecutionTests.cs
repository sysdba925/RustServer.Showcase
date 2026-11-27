using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using RustServer.Control.Application.ManualUpdate;
using RustServer.Control.Application.Operations;
using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Domain.ManualUpdate;
using RustServer.Control.Domain.Operations;
using RustServer.Control.Domain.ReleaseApply;
using RustServer.Control.Infrastructure.ReleaseApply;
using RustServer.Control.Infrastructure.ManualUpdate;

namespace RustServer.Control.Tests.ManualUpdate;

public sealed class CheckSourceExecutionTests
{
    [Fact]
    public async Task AppliedPublishedReleaseCompletesWithVerifiedArchiveAndDurableResultWithoutChangingRuntime()
    {
        using var source = new SourceFixture();
        await source.ApplyAsync();
        var installedPath = Path.Combine(source.Options.StateRoot, "installed-release.json");
        var installedBefore = File.ReadAllText(installedPath);
        var marker = Path.Combine(source.Options.RuntimeRoot, "unchanged.txt");
        Directory.CreateDirectory(source.Options.RuntimeRoot);
        File.WriteAllText(marker, "server runtime");

        using var factory = new SourceApiFactory(source);
        using var client = factory.CreateClient();
        var (id, workflowId) = await SubmitAsync(client);
        var operation = await WaitForTerminalAsync(client, id);

        Assert.Equal("Completed", operation["status"]?.GetValue<string>());
        Assert.Equal("CheckSource", operation["type"]?.GetValue<string>());
        Assert.Equal("CheckingCleanArchive", operation["step"]?.GetValue<string>());
        Assert.Equal(100, operation["progress"]?.GetValue<int>());
        Assert.Null(operation["errorDetails"]);
        Assert.Equal(workflowId, operation["workflowId"]?.GetValue<Guid>());
        Assert.NotEmpty(operation["logs"]?.AsArray() ?? []);
        Assert.Equal(source.Applied.ReleaseId, operation["result"]?["appliedReleaseId"]?.GetValue<string>());
        Assert.Equal(source.Applied.RustBuildId, operation["result"]?["rustBuildId"]?.GetValue<string>());
        var archiveReference = operation["result"]?["cleanRustArchiveReference"]?.GetValue<string>();
        Assert.Equal(new ReleaseApplyFileLayout(source.Options).CachedArchive(
            source.Applied.ReleaseId, source.Applied.RustArchive.FileName), archiveReference);
        Assert.True(await FileReleaseArchiveCache.VerifyAsync(
            archiveReference!, source.Applied.RustArchive, CancellationToken.None));
        Assert.Equal(1, source.Remote.ArchiveReads);
        Assert.Equal("server runtime", File.ReadAllText(marker));
        Assert.Equal(installedBefore, File.ReadAllText(installedPath));

        using var response = await client.GetAsync("/api/releases/management/state");
        response.EnsureSuccessStatusCode();
        var state = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.Equal("WaitingForOperator", state["status"]?.GetValue<string>());
        Assert.Contains(state["completedStages"]!.AsArray(),
            value => value?.GetValue<string>() == "Source");
        Assert.Equal(source.Applied.ReleaseId, state["sourceRelease"]?["releaseId"]?.GetValue<string>());
        Assert.Equal(id, state["operationHistory"]?[0]?["id"]?.GetValue<Guid>());

        // The worker's exact result and history are persisted in the original store,
        // not a second queue store or a volatile status map.
        var durable = new FileManualUpdateWorkflowStore(
            source.Options, new ManualUpdateWorkflowStateMachine());
        var reopened = await durable.LoadAsync();
        Assert.Equal(workflowId, reopened.WorkflowId);
        Assert.Equal(ManualUpdateOperationStatus.Completed,
            Assert.Single(reopened.OperationHistory).Status);
        Assert.Equal(archiveReference, reopened.StageResults.Source?.CleanRustArchiveReference);
    }

    [Fact]
    public async Task InvalidArchiveFailsWhenPublishedChecksumMatchesMalformedZip()
    {
        using var source = new SourceFixture();
        // Checksum and size match the published manifest, but ZIP structure is invalid.
        source.ConfigureArchive(Encoding.UTF8.GetBytes("not-a-zip"));
        await source.ApplyAsync();
        using var factory = new SourceApiFactory(source);
        using var client = factory.CreateClient();

        var (id, _) = await SubmitAsync(client);
        var operation = await WaitForTerminalAsync(client, id);
        Assert.Equal("Failed", operation["status"]?.GetValue<string>());
        Assert.Equal("CleanArchiveInvalid", operation["errorDetails"]?["code"]?.GetValue<string>());
        Assert.Null(operation["result"]);
        await AssertSourceIncompleteAsync(client);
    }

    [Fact]
    public async Task ConcurrentRequestAndReleaseApplyReservationAreRejected()
    {
        using var source = new SourceFixture();
        await source.ApplyAsync();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var unblock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.Remote.BeforeManifest = async cancellationToken =>
        {
            started.TrySetResult();
            await unblock.Task.WaitAsync(cancellationToken);
        };
        using var factory = new SourceApiFactory(source);
        using var client = factory.CreateClient();

        var (id, _) = await SubmitAsync(client);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        using var conflict = await client.PostAsync("/api/releases/management/source/check",
            new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Null(factory.Services.GetRequiredService<IOperationStore>()
            .TryCreateServerMutation(OperationType.ReleaseApply));

        unblock.SetResult();
        var completed = await WaitForTerminalAsync(client, id);
        Assert.Equal("Completed", completed["status"]?.GetValue<string>());
        Assert.Single((await factory.Services.GetRequiredService<IManualUpdateWorkflowStore>()
            .LoadAsync()).OperationHistory);
    }

    private static async Task<(Guid Id, Guid Workflow)> SubmitAsync(HttpClient client)
    {
        using var result = await client.PostAsync("/api/releases/management/source/check",
            new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Accepted, result.StatusCode);
        var json = JsonNode.Parse(await result.Content.ReadAsStringAsync())!;
        var id = json["operationId"]!.GetValue<Guid>();
        var workflowId = json["workflowId"]!.GetValue<Guid>();
        Assert.Equal($"/api/operations/{id}", result.Headers.Location?.ToString());
        return (id, workflowId);
    }

    private static async Task<JsonNode> WaitForTerminalAsync(HttpClient client, Guid id)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            using var response = await client.GetAsync($"/api/operations/{id}");
            response.EnsureSuccessStatusCode();
            var operation = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
            if (operation["status"]?.GetValue<string>() is "Completed" or "Failed" or "Interrupted")
            {
                return operation;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException($"CheckSource operation '{id}' did not finish.");
    }

    private static async Task AssertSourceIncompleteAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/releases/management/state");
        response.EnsureSuccessStatusCode();
        var snapshot = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.Empty(snapshot["completedStages"]!.AsArray());
        Assert.Null(snapshot["sourceRelease"]);
        Assert.Equal("Failed", snapshot["status"]?.GetValue<string>());
    }

    private sealed class SourceApiFactory(SourceFixture fixture) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Production);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(fixture.Options);
                services.RemoveAll<IReleaseRemoteStorage>();
                services.AddSingleton<IReleaseRemoteStorage>(fixture.Remote);
            });
        }
    }

    private sealed class SourceFixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(),
            "check-source-" + Guid.NewGuid().ToString("N"));

        public ReleaseApplyOptions Options { get; }
        public ReleasePackage Applied { get; private set; } = null!;
        public FakeRemote Remote { get; } = new();

        public SourceFixture()
        {
            Options = new ReleaseApplyOptions
            {
                Repository = "example/releases",
                RuntimeRoot = Path.Combine(_root, "runtime"),
                CacheRoot = Path.Combine(_root, "cache"),
                WorkspaceRoot = Path.Combine(_root, "workspace"),
                StateRoot = Path.Combine(_root, "state")
            };
            ConfigureArchive(CreateRustZip());
        }

        public void ConfigureArchive(byte[] rustBytes)
        {
            Remote.ArchiveBytes = rustBytes;
            Applied = new ReleasePackage("rust-25908376-oxide-1", "25908376", "oxide-1",
                new ReleaseArchive("rust.zip",
                    Convert.ToHexString(SHA256.HashData(rustBytes)), rustBytes.Length),
                new ReleaseArchive("oxide.zip", new string('a', 64), 120));
            Remote.Published = Applied;
        }

        public Task ApplyAsync() => new FileReleaseApplyCommitter(Options)
            .CommitAsync(Applied, Guid.NewGuid());

        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        private static byte[] CreateRustZip()
        {
            using var buffer = new MemoryStream();
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                var entry = zip.CreateEntry("RustDedicated_Data/boot.bin");
                using var stream = entry.Open();
                stream.Write([1, 2, 3, 4]);
            }

            return buffer.ToArray();
        }
    }

    private sealed class FakeRemote : IReleaseRemoteStorage
    {
        public ReleasePackage? Published { get; set; }
        public byte[] ArchiveBytes { get; set; } = [];
        public Func<CancellationToken, Task>? BeforeManifest { get; set; }
        public int ArchiveReads { get; private set; }

        public Task<IReadOnlyList<ReleaseSummary>> ListReleasesAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ReleaseSummary>>([]);

        public async Task<ReleasePackage> GetReleaseAsync(
            string releaseId, CancellationToken cancellationToken = default)
        {
            if (BeforeManifest is not null)
            {
                await BeforeManifest(cancellationToken);
            }

            return Published ?? throw new InvalidDataException("The release manifest is missing.");
        }

        public Task<Stream> OpenArchiveAsync(
            string releaseId, ReleaseArchive archive,
            CancellationToken cancellationToken = default)
        {
            ArchiveReads++;
            return Task.FromResult<Stream>(new MemoryStream(ArchiveBytes, writable: false));
        }
    }
}
