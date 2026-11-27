using System.Text.Json;
using RustServer.Control.Application.Processes;
using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Infrastructure.Servers;
using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Tests;

public sealed class RustServerUpdaterTests
{
    [Fact]
    public async Task UpdateAsync_StagesSteamCmdAndAppliesFilesWithoutErasingUserData()
    {
        using var fixture = new ManualUpdateTestFixture();
        var managed = Path.Combine(fixture.RuntimeRoot, "RustDedicated_Data", "Managed");
        Directory.CreateDirectory(managed);
        File.WriteAllText(Path.Combine(managed, "legacy.dll"), "keep");
        var world = Path.Combine(fixture.RuntimeRoot, "server", "identity", "world.sav");
        Directory.CreateDirectory(Path.GetDirectoryName(world)!);
        File.WriteAllText(world, "save");

        var executor = new DelegatingProcessExecutor((request, _) =>
        {
            var staging = DelegatingProcessExecutor.StagingPath(request);
            Assert.NotEqual(fixture.RuntimeRoot, staging);
            Directory.CreateDirectory(Path.Combine(staging, "RustDedicated_Data", "Managed"));
            File.WriteAllText(Path.Combine(staging, "RustDedicated_Data", "Managed", "Facepunch.Sqlite.dll"), "new");
            File.WriteAllText(Path.Combine(staging, "RustDedicated"), "binary");
            return Task.FromResult(new ProcessExecutionResult(0, "updated", ""));
        });

        var result = await fixture.CreateRustUpdater(executor).UpdateAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(0, result.ExitCode);
        var request = Assert.Single(executor.Requests);
        Assert.Equal("docker", request.FileName);
        Assert.Equal(
            ["compose", "-f", "C:\\steamcmd\\compose.yml", "run", "--rm", "steamcmd"],
            request.Arguments);
        Assert.Equal("new", File.ReadAllText(Path.Combine(managed, "Facepunch.Sqlite.dll")));
        Assert.False(File.Exists(Path.Combine(managed, "legacy.dll")));
        Assert.Equal("save", File.ReadAllText(world));
        fixture.AssertStagingClean();
    }

    [Fact]
    public async Task UpdateAsync_WhenSteamCmdFails_DoesNotDeployAndCleansStaging()
    {
        using var fixture = new ManualUpdateTestFixture();
        var executor = new DelegatingProcessExecutor((request, _) =>
        {
            File.WriteAllText(Path.Combine(DelegatingProcessExecutor.StagingPath(request), "partial"), "partial");
            return Task.FromResult(new ProcessExecutionResult(23, "", "update failed"));
        });

        var result = await fixture.CreateRustUpdater(executor).UpdateAsync();

        Assert.False(result.Succeeded);
        Assert.Equal(23, result.ExitCode);
        Assert.False(File.Exists(Path.Combine(fixture.RuntimeRoot, "partial")));
        fixture.AssertStagingClean();
    }

    [Fact]
    public async Task UpdateAsync_WhenCancelled_CleansStagingAndDoesNotApply()
    {
        using var fixture = new ManualUpdateTestFixture();
        using var cts = new CancellationTokenSource();
        var executor = new DelegatingProcessExecutor((request, token) =>
        {
            File.WriteAllText(Path.Combine(DelegatingProcessExecutor.StagingPath(request), "partial"), "partial");
            throw new OperationCanceledException(token);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.CreateRustUpdater(executor).UpdateAsync(cts.Token));

        Assert.Equal(cts.Token, executor.LastToken);
        Assert.False(File.Exists(Path.Combine(fixture.RuntimeRoot, "partial")));
        fixture.AssertStagingClean();
    }

    [Fact]
    public async Task UpdateAsync_WhenOxideIsInstalled_PrestagesAndReappliesItAfterRust()
    {
        using var fixture = new ManualUpdateTestFixture();
        var managed = Path.Combine(fixture.RuntimeRoot, "RustDedicated_Data", "Managed");
        Directory.CreateDirectory(managed);
        File.WriteAllText(Path.Combine(managed, "Oxide.Core.dll"), "old oxide");
        File.WriteAllText(Path.Combine(managed, "Assembly-CSharp.dll"), "old patched");

        var executor = new DelegatingProcessExecutor((request, _) =>
        {
            var stageManaged = Path.Combine(
                DelegatingProcessExecutor.StagingPath(request), "RustDedicated_Data", "Managed");
            Directory.CreateDirectory(stageManaged);
            if (request.Arguments.Last() == "steamcmd")
            {
                File.WriteAllText(Path.Combine(stageManaged, "Assembly-CSharp.dll"), "rust version");
            }
            else
            {
                File.WriteAllText(Path.Combine(stageManaged, "Assembly-CSharp.dll"), "oxide patched");
                File.WriteAllText(Path.Combine(stageManaged, "Oxide.Core.dll"), "new oxide");
            }
            return Task.FromResult(new ProcessExecutionResult(0, "", ""));
        });

        var result = await fixture.CreateRustUpdater(executor).UpdateAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(2, executor.Requests.Count);
        Assert.Equal("steamcmd", executor.Requests[0].Arguments.Last());
        Assert.Equal("oxide", executor.Requests[1].Arguments.Last());
        Assert.Equal("oxide patched", File.ReadAllText(Path.Combine(managed, "Assembly-CSharp.dll")));
        Assert.Equal("new oxide", File.ReadAllText(Path.Combine(managed, "Oxide.Core.dll")));
        fixture.AssertStagingClean();
    }

    [Fact]
    public async Task UpdateAsync_WhenOxideDownloadFails_DoesNotReplaceExistingRust()
    {
        using var fixture = new ManualUpdateTestFixture();
        var managed = Path.Combine(fixture.RuntimeRoot, "RustDedicated_Data", "Managed");
        Directory.CreateDirectory(managed);
        File.WriteAllText(Path.Combine(managed, "Oxide.Core.dll"), "old oxide");
        File.WriteAllText(Path.Combine(managed, "Assembly-CSharp.dll"), "old patched");

        var executor = new DelegatingProcessExecutor((request, _) =>
        {
            var stageManaged = Path.Combine(
                DelegatingProcessExecutor.StagingPath(request), "RustDedicated_Data", "Managed");
            Directory.CreateDirectory(stageManaged);
            File.WriteAllText(Path.Combine(stageManaged, "Assembly-CSharp.dll"), "new");
            var exitCode = request.Arguments.Last() == "oxide" ? 42 : 0;
            return Task.FromResult(new ProcessExecutionResult(exitCode, "", ""));
        });

        var result = await fixture.CreateRustUpdater(executor).UpdateAsync();

        Assert.False(result.Succeeded);
        Assert.Equal(42, result.ExitCode);
        Assert.Equal("old patched", File.ReadAllText(Path.Combine(managed, "Assembly-CSharp.dll")));
        Assert.Equal("old oxide", File.ReadAllText(Path.Combine(managed, "Oxide.Core.dll")));
        fixture.AssertStagingClean();
    }

    [Fact]
    public async Task UpdateAsync_RepeatedInstallationUpdatesFilesAndKeepsWorldSave()
    {
        using var fixture = new ManualUpdateTestFixture();
        var save = Path.Combine(fixture.RuntimeRoot, "server", "identity", "world.sav");
        Directory.CreateDirectory(Path.GetDirectoryName(save)!);
        File.WriteAllText(save, "world");
        var downloads = 0;

        var executor = new DelegatingProcessExecutor((request, _) =>
        {
            downloads++;
            File.WriteAllText(
                Path.Combine(DelegatingProcessExecutor.StagingPath(request), "RustDedicated"),
                "version " + downloads);
            return Task.FromResult(new ProcessExecutionResult(0, "", ""));
        });

        var updater = fixture.CreateRustUpdater(executor);
        Assert.True((await updater.UpdateAsync()).Succeeded);
        Assert.True((await updater.UpdateAsync()).Succeeded);

        Assert.Equal("version 2", File.ReadAllText(Path.Combine(fixture.RuntimeRoot, "RustDedicated")));
        Assert.Equal("world", File.ReadAllText(save));
        Assert.Equal(2, downloads);
        fixture.AssertStagingClean();
    }

    [Fact]
    public async Task UpdateAsync_InvalidStagedPayloadDoesNotChangeRuntimeAndCleansStaging()
    {
        using var fixture = new ManualUpdateTestFixture();
        File.WriteAllText(Path.Combine(fixture.RuntimeRoot, "RustDedicated"), "old");
        var executor = new DelegatingProcessExecutor((request, _) =>
        {
            var stage = DelegatingProcessExecutor.StagingPath(request);
            Directory.CreateDirectory(Path.Combine(stage, "server"));
            File.WriteAllText(Path.Combine(stage, "RustDedicated"), "bad");
            return Task.FromResult(new ProcessExecutionResult(0, "", ""));
        });

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            fixture.CreateRustUpdater(executor).UpdateAsync());

        Assert.Equal("old", File.ReadAllText(Path.Combine(fixture.RuntimeRoot, "RustDedicated")));
        fixture.AssertStagingClean();
    }

    [Fact]
    public async Task UpdateAsync_WhenRustApplyFails_StillAttemptsToRestoreInstalledOxide()
    {
        using var fixture = new ManualUpdateTestFixture();
        var managed = Path.Combine(fixture.RuntimeRoot, "RustDedicated_Data", "Managed");
        Directory.CreateDirectory(managed);
        File.WriteAllText(Path.Combine(managed, "Oxide.Core.dll"), "installed");
        var oxideApplier = new RecordingOxideApplier();
        var executor = new DelegatingProcessExecutor((request, _) =>
        {
            File.WriteAllText(Path.Combine(DelegatingProcessExecutor.StagingPath(request), "payload"), "data");
            return Task.FromResult(new ProcessExecutionResult(0, "", ""));
        });
        var updater = new RustServerUpdater(
            executor,
            new RustServerUpdateOptions { SteamCmdComposePath = "steamcmd-compose" },
            new OxideUpdateOptions { OxideComposePath = "oxide-compose" },
            fixture.ReleaseOptions,
            new FailingRustApplier(),
            oxideApplier);

        await Assert.ThrowsAsync<IOException>(() => updater.UpdateAsync());

        Assert.Equal(1, oxideApplier.Calls);
        fixture.AssertStagingClean();
    }

    [Fact]
    public async Task UpdateResponse_DoesNotSerializeLargeProcessOutput()
    {
        using var fixture = new ManualUpdateTestFixture();
        var executor = new DelegatingProcessExecutor((request, _) =>
        {
            File.WriteAllText(Path.Combine(DelegatingProcessExecutor.StagingPath(request), "RustDedicated"), "binary");
            return Task.FromResult(new ProcessExecutionResult(0, new string('o', 100_000), new string('e', 100_000)));
        });

        var response = await fixture.CreateRustUpdater(executor).UpdateAsync();
        var json = JsonSerializer.Serialize(response, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var document = JsonDocument.Parse(json);

        Assert.Equal(2, document.RootElement.EnumerateObject().Count());
        Assert.True(document.RootElement.TryGetProperty("succeeded", out _));
        Assert.True(document.RootElement.TryGetProperty("exitCode", out _));
        Assert.True(json.Length < 100);
    }

    private sealed class FailingRustApplier : IRustRuntimeApplier
    {
        public Task ValidateAsync(string cleanRustRoot, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task ApplyAsync(string cleanRustRoot, CancellationToken cancellationToken = default) =>
            Task.FromException(new IOException("simulated failure during Rust application"));
    }

    private sealed class RecordingOxideApplier : IOxideRuntimeApplier
    {
        public int Calls { get; private set; }

        public Task ApplyAsync(string cleanOxideRoot, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.CompletedTask;
        }
    }

}
