using System.Text.Json;
using RustServer.Control.Application.Processes;
using RustServer.Control.Infrastructure.Servers;
using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Tests;

public sealed class OxideUpdaterTests
{
    [Fact]
    public async Task UpdateAsync_StagesOxideAndPreservesConfigAndPlugins()
    {
        using var fixture = new ManualUpdateTestFixture();
        var config = Path.Combine(fixture.RuntimeRoot, "oxide", "config", "plugin.json");
        var plugin = Path.Combine(fixture.RuntimeRoot, "oxide", "plugins", "my-plugin.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        Directory.CreateDirectory(Path.GetDirectoryName(plugin)!);
        File.WriteAllText(config, "custom");
        File.WriteAllText(plugin, "plugin");
        var executor = new DelegatingProcessExecutor((request, _) =>
        {
            var staging = DelegatingProcessExecutor.StagingPath(request);
            Assert.NotEqual(fixture.RuntimeRoot, staging);
            var managed = Path.Combine(staging, "RustDedicated_Data", "Managed");
            Directory.CreateDirectory(managed);
            File.WriteAllText(Path.Combine(managed, "Oxide.Core.dll"), "oxide");
            return Task.FromResult(new ProcessExecutionResult(0, "updated", ""));
        });

        var result = await fixture.CreateOxideUpdater(executor).UpdateAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(0, result.ExitCode);
        var request = Assert.Single(executor.Requests);
        Assert.Equal("docker", request.FileName);
        Assert.Equal(
            ["compose", "-f", "C:\\oxide\\compose.yml", "run", "--rm", "oxide"],
            request.Arguments);
        Assert.Equal("oxide", File.ReadAllText(Path.Combine(
            fixture.RuntimeRoot, "RustDedicated_Data", "Managed", "Oxide.Core.dll")));
        Assert.Equal("custom", File.ReadAllText(config));
        Assert.Equal("plugin", File.ReadAllText(plugin));
        fixture.AssertStagingClean();
    }

    [Fact]
    public async Task UpdateAsync_WhenComposeFails_CleansStagingWithoutApplying()
    {
        using var fixture = new ManualUpdateTestFixture();
        var executor = new DelegatingProcessExecutor((request, _) =>
        {
            File.WriteAllText(Path.Combine(DelegatingProcessExecutor.StagingPath(request), "failed"), "failed");
            return Task.FromResult(new ProcessExecutionResult(23, "", ""));
        });

        var result = await fixture.CreateOxideUpdater(executor).UpdateAsync();

        Assert.False(result.Succeeded);
        Assert.Equal(23, result.ExitCode);
        Assert.False(File.Exists(Path.Combine(fixture.RuntimeRoot, "failed")));
        fixture.AssertStagingClean();
    }

    [Fact]
    public async Task UpdateAsync_WhenCancelled_CleansStaging()
    {
        using var fixture = new ManualUpdateTestFixture();
        using var cancellation = new CancellationTokenSource();
        var executor = new DelegatingProcessExecutor((request, token) =>
        {
            File.WriteAllText(Path.Combine(DelegatingProcessExecutor.StagingPath(request), "partial"), "partial");
            throw new OperationCanceledException(token);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.CreateOxideUpdater(executor).UpdateAsync(cancellation.Token));

        Assert.Equal(cancellation.Token, executor.LastToken);
        fixture.AssertStagingClean();
    }

    [Fact]
    public async Task UpdateAsync_WhenComposePathMissing_ThrowsConfigurationException()
    {
        using var fixture = new ManualUpdateTestFixture();
        var executor = new DelegatingProcessExecutor((_, _) =>
            Task.FromResult(new ProcessExecutionResult(0, "", "")));
        var updater = new OxideUpdater(
            executor,
            new OxideUpdateOptions(),
            fixture.ReleaseOptions,
            new RustServer.Control.Infrastructure.ReleaseApply.OxideRuntimeApplier(fixture.ReleaseOptions));

        var exception = await Assert.ThrowsAsync<OxideUpdateConfigurationException>(() => updater.UpdateAsync());

        Assert.Equal("Configuration value 'OxideUpdate:OxideComposePath' is required.", exception.Message);
        Assert.Empty(executor.Requests);
    }

    [Fact]
    public async Task UpdateAsync_RepeatedOxideUpdatesReplaceFilesAndPreservePlugins()
    {
        using var fixture = new ManualUpdateTestFixture();
        var plugin = Path.Combine(fixture.RuntimeRoot, "oxide", "plugins", "custom.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(plugin)!);
        File.WriteAllText(plugin, "custom");
        var downloads = 0;

        var executor = new DelegatingProcessExecutor((request, _) =>
        {
            downloads++;
            File.WriteAllText(
                Path.Combine(DelegatingProcessExecutor.StagingPath(request), "Oxide.Core.dll"),
                "version " + downloads);
            return Task.FromResult(new ProcessExecutionResult(0, "", ""));
        });

        var updater = fixture.CreateOxideUpdater(executor);
        Assert.True((await updater.UpdateAsync()).Succeeded);
        Assert.True((await updater.UpdateAsync()).Succeeded);

        Assert.Equal("version 2", File.ReadAllText(Path.Combine(fixture.RuntimeRoot, "Oxide.Core.dll")));
        Assert.Equal("custom", File.ReadAllText(plugin));
        Assert.Equal(2, downloads);
        fixture.AssertStagingClean();
    }

    [Fact]
    public async Task UpdateAsync_WhenPayloadEmpty_FailsWithoutChangingRuntime()
    {
        using var fixture = new ManualUpdateTestFixture();
        var executor = new DelegatingProcessExecutor((_, _) =>
            Task.FromResult(new ProcessExecutionResult(0, "", "")));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            fixture.CreateOxideUpdater(executor).UpdateAsync());

        fixture.AssertStagingClean();
    }

    [Fact]
    public async Task UpdateResponse_DoesNotSerializeLargeProcessOutput()
    {
        using var fixture = new ManualUpdateTestFixture();
        var executor = new DelegatingProcessExecutor((request, _) =>
        {
            File.WriteAllText(Path.Combine(DelegatingProcessExecutor.StagingPath(request), "Oxide.Core.dll"), "oxide");
            return Task.FromResult(new ProcessExecutionResult(0, new string('o', 100_000), new string('e', 100_000)));
        });

        var response = await fixture.CreateOxideUpdater(executor).UpdateAsync();
        var json = JsonSerializer.Serialize(response, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var document = JsonDocument.Parse(json);

        Assert.Equal(2, document.RootElement.EnumerateObject().Count());
        Assert.True(document.RootElement.TryGetProperty("succeeded", out _));
        Assert.True(document.RootElement.TryGetProperty("exitCode", out _));
        Assert.True(json.Length < 100);
    }
}
