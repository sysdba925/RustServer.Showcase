using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RustServer.Plugins.Features.PluginManagement.Baseline;
using Xunit;

namespace RustServer.Plugins.Tests;

public sealed class DisabledPluginWorkflowTests
{
    [Fact]
    public async Task ApplyUpdatesDisabledPluginContentWithoutEnablingAndAdvancesBaseline()
    {
        using var plugins = await GitTestRepository.CreateAsync();
        using var configs = await GitTestRepository.CreateAsync();
        using var runtime = new RuntimeRoot();
        var head = await plugins.AddRemoteCommitAsync("ZoneManager.cs", "release v2"u8.ToArray());
        var disabled = runtime.File("ZoneManager.cs.disabled");
        await File.WriteAllTextAsync(disabled, "release v1");

        using var factory = MakeFactory(plugins, configs, runtime);
        using var client = factory.CreateClient();
        using var response = await client.PostAsync("/api/source/apply",
            new StringContent("{\"source\":\"development\"}", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("release v2", await File.ReadAllTextAsync(disabled));
        Assert.False(File.Exists(runtime.File("ZoneManager.cs")));
        var baseline = await factory.Services.GetRequiredService<IBaselineStore>().GetAsync(CancellationToken.None);
        Assert.Equal(head, baseline?.PluginsCommit.Value);
        using var diff = await client.GetAsync("/api/runtime/diff");
        diff.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await diff.Content.ReadAsStringAsync());
        Assert.Empty(json.RootElement.GetProperty("changes").EnumerateArray());
    }

    [Fact]
    public async Task RevertRestoresDisabledPluginContentWithoutEnabling()
    {
        using var plugins = await GitTestRepository.CreateAsync();
        using var configs = await GitTestRepository.CreateAsync();
        using var runtime = new RuntimeRoot();
        await plugins.AddRemoteCommitAsync("ZoneManager.cs", "baseline bytes"u8.ToArray());
        var disabled = runtime.File("ZoneManager.cs.disabled");

        using var factory = MakeFactory(plugins, configs, runtime);
        using var client = factory.CreateClient();
        using (var applied = await client.PostAsync("/api/source/apply",
            new StringContent("{\"source\":\"development\"}", Encoding.UTF8, "application/json")))
        {
            Assert.Equal(HttpStatusCode.Accepted, applied.StatusCode);
        }

        // A normal new script was created as enabled by Apply. Disable while Rust is stopped.
        File.Move(runtime.File("ZoneManager.cs"), disabled);
        await File.WriteAllTextAsync(disabled, "locally patched");
        using var diff = await client.GetAsync("/api/runtime/diff");
        diff.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await diff.Content.ReadAsStringAsync());
        var modified = Assert.Single(json.RootElement.GetProperty("changes").EnumerateArray());
        Assert.Equal("modified", modified.GetProperty("change").GetString());
        Assert.Equal("oxide/plugins/ZoneManager.cs", modified.GetProperty("path").GetString());

        using var reverted = await client.PostAsync("/api/runtime/revert", content: null);
        Assert.Equal(HttpStatusCode.Accepted, reverted.StatusCode);
        Assert.Equal("baseline bytes", await File.ReadAllTextAsync(disabled));
        Assert.False(File.Exists(runtime.File("ZoneManager.cs")));
    }

    [Fact]
    public async Task CommitOfDisabledPluginUsesNormalCsGitPath()
    {
        using var plugins = await GitTestRepository.CreateAsync();
        using var configs = await GitTestRepository.CreateAsync();
        using var runtime = new RuntimeRoot();
        await plugins.AddRemoteCommitAsync("ZoneManager.cs", "baseline"u8.ToArray());

        using var factory = MakeFactory(plugins, configs, runtime);
        using var client = factory.CreateClient();
        using (var applied = await client.PostAsync("/api/source/apply",
            new StringContent("{\"source\":\"development\"}", Encoding.UTF8, "application/json")))
        {
            Assert.Equal(HttpStatusCode.Accepted, applied.StatusCode);
        }

        var disabled = runtime.File("ZoneManager.cs.disabled");
        File.Move(runtime.File("ZoneManager.cs"), disabled);
        await File.WriteAllTextAsync(disabled, "fixed disabled script");
        using var committed = await client.PostAsync("/api/runtime/commit",
            new StringContent(
                "{\"message\":\"Fix disabled script\",\"changes\":[{\"repository\":\"plugins\",\"path\":\"oxide/plugins/ZoneManager.cs\"}]}",
                Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.Accepted, committed.StatusCode);
        Assert.Equal("fixed disabled script",
            Encoding.UTF8.GetString(await plugins.GetRemoteFileAsync("develop", "ZoneManager.cs")));
        Assert.True(File.Exists(disabled));
        Assert.False(File.Exists(runtime.File("ZoneManager.cs")));
        using var diff = await client.GetAsync("/api/runtime/diff");
        diff.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await diff.Content.ReadAsStringAsync());
        Assert.Empty(json.RootElement.GetProperty("changes").EnumerateArray());
    }

    private static PluginApplicationFactory MakeFactory(
        GitTestRepository plugins, GitTestRepository configs, RuntimeRoot runtime) =>
        new(new Dictionary<string, string?>
        {
            ["PluginManagement:StateRootPath"] = Path.Combine(runtime.Root, "state"),
            ["PluginManagement:Repositories:Plugins:WorkspacePath"] = plugins.WorkspacePath,
            ["PluginManagement:Repositories:Configs:WorkspacePath"] = configs.WorkspacePath,
            ["PluginManagement:Runtime:ServerRootPath"] = runtime.ServerRoot
        });

    private sealed class RuntimeRoot : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(), "RustServer.Plugins.Tests", Guid.NewGuid().ToString("N"));

        public string ServerRoot => Path.Combine(Root, "server");

        public RuntimeRoot() => Directory.CreateDirectory(Path.Combine(ServerRoot, "oxide", "plugins"));

        public string File(string name) => Path.Combine(ServerRoot, "oxide", "plugins", name);

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }
}
