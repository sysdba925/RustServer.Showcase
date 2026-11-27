using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using RustServer.Plugins.Features.PluginManagement.Runtime;
using Xunit;

namespace RustServer.Plugins.Tests;

public sealed class RuntimePluginStateApiTests
{
    [Fact]
    public async Task UploadScriptRejectsZipAndWrongFilenameWithoutChangingRuntime()
    {
        using var context = new RuntimeFixture();
        context.Put("ATMSystem.cs", "original");
        using var factory = context.CreateFactory();
        using var client = factory.CreateClient();

        using var archiveForm = new MultipartFormDataContent();
        archiveForm.Add(new StringContent("oxide/plugins/ATMSystem.cs"), "path");
        archiveForm.Add(new ByteArrayContent("archive"u8.ToArray()), "file", "ATMSystem.zip");
        using var archiveResponse = await client.PostAsync("/api/runtime/plugins/upload-script", archiveForm);
        Assert.Equal(HttpStatusCode.BadRequest, archiveResponse.StatusCode);

        using var wrongForm = new MultipartFormDataContent();
        wrongForm.Add(new StringContent("oxide/plugins/ATMSystem.cs"), "path");
        wrongForm.Add(new ByteArrayContent("replacement"u8.ToArray()), "file", "Different.cs");
        using var wrongResponse = await client.PostAsync("/api/runtime/plugins/upload-script", wrongForm);
        Assert.Equal(HttpStatusCode.BadRequest, wrongResponse.StatusCode);
        Assert.Equal("original", File.ReadAllText(context.File("ATMSystem.cs")));
    }

    [Fact]
    public async Task UploadScriptAboveFormerTwoMiBLimitPassesSizeGate()
    {
        using var context = new RuntimeFixture();
        context.Put("ATMSystem.cs", "original");
        using var factory = context.CreateFactory();
        using var client = factory.CreateClient();

        // Missing Baseline is the expected downstream guard. A request over 2 MiB
        // must reach it instead of returning 413.
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("oxide/plugins/ATMSystem.cs"), "path");
        var source = new byte[3 * 1024 * 1024];
        Array.Fill(source, (byte)'x'); // nonempty valid UTF-8 script-like payload
        form.Add(new ByteArrayContent(source), "file", "ATMSystem.cs");
        using var response = await client.PostAsync("/api/runtime/plugins/upload-script", form);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("BaselineNotInitialized", json.RootElement.GetProperty("code").GetString());
        Assert.Equal("original", File.ReadAllText(context.File("ATMSystem.cs")));
    }

    [Fact]
    public async Task UploadScriptAboveTwentyMiBLimitReturnsPayloadTooLarge()
    {
        using var context = new RuntimeFixture();
        context.Put("ATMSystem.cs", "original");
        using var factory = context.CreateFactory();
        using var client = factory.CreateClient();

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("oxide/plugins/ATMSystem.cs"), "path");
        form.Add(new ByteArrayContent(new byte[20 * 1024 * 1024 + 1]), "file", "ATMSystem.cs");
        using var response = await client.PostAsync("/api/runtime/plugins/upload-script", form);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("original", File.ReadAllText(context.File("ATMSystem.cs")));
    }

    [Fact]
    public async Task UploadScriptWithoutAppliedBaselineIsRejectedBeforeWrite()
    {
        using var context = new RuntimeFixture();
        context.Put("ATMSystem.cs.disabled", "original");
        using var factory = context.CreateFactory();
        using var client = factory.CreateClient();

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("oxide/plugins/ATMSystem.cs"), "path");
        form.Add(new ByteArrayContent("replacement"u8.ToArray()), "file", "ATMSystem.cs");
        using var response = await client.PostAsync("/api/runtime/plugins/upload-script", form);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("BaselineNotInitialized", json.RootElement.GetProperty("code").GetString());
        Assert.Equal("original", File.ReadAllText(context.File("ATMSystem.cs.disabled")));
        Assert.False(File.Exists(context.File("ATMSystem.cs")));
    }

    [Fact]
    public async Task ListWorksWithoutBaselineAndPreservesLogicalName()
    {
        using var context = new RuntimeFixture();
        context.Put("ZoneManager.cs", "data1");
        context.Put("OldPlugin.cs.disabled", "data2");
        context.Put("Archive.zip", "not a script");
        using var factory = context.CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/runtime/plugins");
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var plugins = json.RootElement.GetProperty("plugins").EnumerateArray().ToArray();

        Assert.Equal(2, plugins.Length);
        Assert.Contains(plugins, p => p.GetProperty("name").GetString() == "ZoneManager" &&
            p.GetProperty("path").GetString() == "oxide/plugins/ZoneManager.cs" &&
            p.GetProperty("state").GetString() == "enabled");
        Assert.Contains(plugins, p => p.GetProperty("name").GetString() == "OldPlugin" &&
            p.GetProperty("path").GetString() == "oxide/plugins/OldPlugin.cs" &&
            p.GetProperty("state").GetString() == "disabled");
    }

    [Fact]
    public async Task ListReadsInfoVersionAndHandlesDisabledAndUnknownScripts()
    {
        using var context = new RuntimeFixture();
        context.Put("ZoneManager.cs", """
            // [Info("Fake", "Author", "99")]
            [Info("Zone Manager",
                  "Author", "3.1.14")]
            public class ZoneManager {}
            """);
        context.Put("OldPlugin.cs.disabled", "[Info(\"Old\", \"Author\", \"1.2.3\")]");
        context.Put("Unknown.cs", "public class Unknown {}");
        context.Put("Broken.cs", "// [Info(\"Ignored\", \"Author\", \"4.0\")]");
        using var factory = context.CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/runtime/plugins");
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var items = json.RootElement.GetProperty("plugins").EnumerateArray().ToArray();

        Assert.Equal("3.1.14", items.Single(x => x.GetProperty("name").GetString() == "ZoneManager")
            .GetProperty("installedVersion").GetString());
        Assert.Equal("1.2.3", items.Single(x => x.GetProperty("name").GetString() == "OldPlugin")
            .GetProperty("installedVersion").GetString());
        Assert.Equal(JsonValueKind.Null, items.Single(x => x.GetProperty("name").GetString() == "Unknown")
            .GetProperty("installedVersion").ValueKind);
        Assert.Equal(JsonValueKind.Null, items.Single(x => x.GetProperty("name").GetString() == "Broken")
            .GetProperty("installedVersion").ValueKind);
    }

    [Fact]
    public async Task StoppedServerToggleDoesNotUseRconAndPreservesBytes()
    {
        using var context = new RuntimeFixture();
        context.Put("ZoneManager.cs", "exact bytes");
        var rcon = new FakeRcon();
        using var factory = context.CreateFactory(false, rcon);
        using var client = factory.CreateClient();
        using var response = await client.PutAsJsonAsync("/api/runtime/plugins/state",
            new { path = "oxide/plugins/ZoneManager.cs", enabled = false });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("disabled", json.RootElement.GetProperty("state").GetString());
        Assert.Equal("skippedServerStopped", json.RootElement.GetProperty("rcon").GetString());
        Assert.Equal("exact bytes", File.ReadAllText(context.File("ZoneManager.cs.disabled")));
        Assert.False(File.Exists(context.File("ZoneManager.cs")));
        Assert.Empty(rcon.Commands);
    }

    [Fact]
    public async Task RunningServerDisableUnloadsBeforeRenameAndEnableLoadsAfterRename()
    {
        using var context = new RuntimeFixture();
        context.Put("ZoneManager.cs", "data");
        var rcon = new FakeRcon();
        using var factory = context.CreateFactory(true, rcon);
        using var client = factory.CreateClient();

        using var disabled = await client.PutAsJsonAsync("/api/runtime/plugins/state",
            new { path = "oxide/plugins/ZoneManager.cs", enabled = false });
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        Assert.Equal("oxide.unload ZoneManager", Assert.Single(rcon.Commands));
        Assert.True(File.Exists(context.File("ZoneManager.cs.disabled")));

        using var enabled = await client.PutAsJsonAsync("/api/runtime/plugins/state",
            new { path = "oxide/plugins/ZoneManager.cs", enabled = true });
        Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        Assert.Equal(new[] { "oxide.unload ZoneManager", "oxide.load ZoneManager" }, rcon.Commands.ToArray());
        Assert.True(File.Exists(context.File("ZoneManager.cs")));
        Assert.False(File.Exists(context.File("ZoneManager.cs.disabled")));
    }

    [Fact]
    public async Task RconUnloadFailureDoesNotRenameAndLoadFailureReportsPartialState()
    {
        using var context = new RuntimeFixture();
        context.Put("ZoneManager.cs", "data");
        var rcon = new FakeRcon { FailCommand = "oxide.unload ZoneManager" };
        using var factory = context.CreateFactory(true, rcon);
        using var client = factory.CreateClient();

        using var failedUnload = await client.PutAsJsonAsync("/api/runtime/plugins/state",
            new { path = "oxide/plugins/ZoneManager.cs", enabled = false });
        Assert.Equal(HttpStatusCode.BadGateway, failedUnload.StatusCode);
        Assert.True(File.Exists(context.File("ZoneManager.cs")));

        rcon.FailCommand = null;
        using var disabled = await client.PutAsJsonAsync("/api/runtime/plugins/state",
            new { path = "oxide/plugins/ZoneManager.cs", enabled = false });
        disabled.EnsureSuccessStatusCode();
        rcon.FailCommand = "oxide.load ZoneManager";

        using var failedLoad = await client.PutAsJsonAsync("/api/runtime/plugins/state",
            new { path = "oxide/plugins/ZoneManager.cs", enabled = true });
        Assert.Equal(HttpStatusCode.BadGateway, failedLoad.StatusCode);
        using var payload = JsonDocument.Parse(await failedLoad.Content.ReadAsStringAsync());
        Assert.Equal("enabled", payload.RootElement.GetProperty("details").GetProperty("state").GetString());
        Assert.True(File.Exists(context.File("ZoneManager.cs")));
    }

    [Fact]
    public async Task CollisionIsVisibleButMutationIsRejected()
    {
        using var context = new RuntimeFixture();
        context.Put("ZoneManager.cs", "enabled");
        context.Put("ZoneManager.cs.disabled", "disabled");
        using var factory = context.CreateFactory();
        using var client = factory.CreateClient();

        using var list = await client.GetAsync("/api/runtime/plugins");
        list.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Equal("conflict", json.RootElement.GetProperty("plugins")[0].GetProperty("state").GetString());
        using var toggle = await client.PutAsJsonAsync("/api/runtime/plugins/state",
            new { path = "oxide/plugins/ZoneManager.cs", enabled = false });
        Assert.Equal(HttpStatusCode.Conflict, toggle.StatusCode);
        Assert.Equal("enabled", File.ReadAllText(context.File("ZoneManager.cs")));
        Assert.Equal("disabled", File.ReadAllText(context.File("ZoneManager.cs.disabled")));
    }

    [Theory]
    [InlineData("../A.cs")]
    [InlineData("oxide/data/A.cs")]
    [InlineData("oxide/plugins/A.zip")]
    [InlineData("oxide/plugins/A.cs.disabled")]
    [InlineData("oxide/plugins/../A.cs")]
    public async Task RejectsUnsafeLogicalPaths(string path)
    {
        using var context = new RuntimeFixture();
        using var factory = context.CreateFactory();
        using var client = factory.CreateClient();
        using var response = await client.PutAsJsonAsync("/api/runtime/plugins/state",
            new { path, enabled = false });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task RestoreAfterDeletionPreservesDisabledPlacementWithoutCreatingEnabledFile()
    {
        using var context = new RuntimeFixture();
        context.Put("ZoneManager.cs.disabled", "snapshot");
        var mapping = new ManagedFileMapping();
        var runtime = new RuntimeFiles(
            Options.Create(new RuntimeOptions { ServerRootPath = context.ServerRoot }), mapping);
        var file = mapping.FromRepositoryPath(
            RustServer.Plugins.Features.PluginManagement.Models.Git.RepositoryId.Plugins, "ZoneManager.cs")!;
        var snapshot = await runtime.ReadAsync(file, CancellationToken.None);
        var placement = await runtime.GetPlacementAsync(file, CancellationToken.None);
        await runtime.DeleteAsync(file, CancellationToken.None);
        await runtime.RestoreAsync(file, snapshot, placement, CancellationToken.None);

        Assert.Equal(RuntimeFilePlacement.Disabled, placement);
        Assert.Equal("snapshot", File.ReadAllText(context.File("ZoneManager.cs.disabled")));
        Assert.False(File.Exists(context.File("ZoneManager.cs")));
    }

    [Fact]
    public async Task UpdatingDisabledFileChangesContentWithoutEnabling()
    {
        using var context = new RuntimeFixture();
        context.Put("ZoneManager.cs.disabled", "v1");
        var mapping = new ManagedFileMapping();
        var runtime = new RuntimeFiles(
            Options.Create(new RuntimeOptions { ServerRootPath = context.ServerRoot }), mapping);
        var file = mapping.FromRepositoryPath(
            RustServer.Plugins.Features.PluginManagement.Models.Git.RepositoryId.Plugins, "ZoneManager.cs")!;
        await runtime.WriteAsync(file, "v2"u8.ToArray(), CancellationToken.None);
        Assert.Equal("v2", File.ReadAllText(context.File("ZoneManager.cs.disabled")));
        Assert.False(File.Exists(context.File("ZoneManager.cs")));
    }

    private sealed class FakeRcon : IPluginRcon
    {
        public ConcurrentQueue<string> Commands { get; } = new();
        public string? FailCommand { get; set; }

        public Task<string> ExecuteAsync(string command, CancellationToken cancellationToken)
        {
            Commands.Enqueue(command);
            if (command == FailCommand)
            {
                throw new PluginRconException("Simulated transport failure.");
            }

            return Task.FromResult("OK");
        }
    }

    private sealed class RuntimeFixture : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(), "RustServer.Plugins.Tests", Guid.NewGuid().ToString("N"));
        public string ServerRoot => Path.Combine(Root, "server");
        private string Plugins => Path.Combine(ServerRoot, "oxide", "plugins");
        public RuntimeFixture() => Directory.CreateDirectory(Plugins);
        public string File(string name) => Path.Combine(Plugins, name);
        public void Put(string name, string content) => System.IO.File.WriteAllText(File(name), content);

        public PluginApplicationFactory CreateFactory(bool running = false, FakeRcon? rcon = null) =>
            new(new Dictionary<string, string?>
            {
                ["PluginManagement:StateRootPath"] = Path.Combine(Root, "state"),
                ["PluginManagement:Runtime:ServerRootPath"] = ServerRoot,
                ["PluginManagement:Repositories:Plugins:WorkspacePath"] = Path.Combine(Root, "gitPlugins"),
                ["PluginManagement:Repositories:Configs:WorkspacePath"] = Path.Combine(Root, "gitConfigs")
            }, serverIsRunning: running, configureServices: services =>
            {
                services.RemoveAll<IPluginRcon>();
                services.AddSingleton<IPluginRcon>(rcon ?? new FakeRcon());
            });

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }
}
