using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RustServer.Plugins.Features.PluginManagement.Baseline;
using RustServer.Plugins.Features.PluginManagement.Models;
using RustServer.Plugins.Features.PluginManagement.Models.Git;
using Xunit;

namespace RustServer.Plugins.Tests;

public sealed class RuntimePluginArchiveApiTests
{
    [Fact]
    public async Task UploadStoresOpaqueZipWithoutChangingDisabledRuntimeScript()
    {
        using var fixture = new ArchiveFixture();
        fixture.InstallDisabled("AdvancedHitBar", "original script");
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();
        await factory.Services.GetRequiredService<IBaselineStore>().SaveAsync(
            new Baseline(PluginEnvironment.Staging, Source.Development,
                new GitCommitSha("aa"), new GitCommitSha("bb"), DateTimeOffset.UtcNow), CancellationToken.None);

        var first = CreateArchive("one");
        using var response = await UploadAsync(client, first);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.GetProperty("changed").GetBoolean());
        Assert.Equal("uploaded-archives/AdvancedHitBar.zip", json.RootElement.GetProperty("storedArchive").GetString());
        Assert.True(Guid.TryParse(json.RootElement.GetProperty("operationId").GetString(), out _));

        var stored = Path.Combine(fixture.StateRoot, "uploaded-archives", "AdvancedHitBar.zip");
        Assert.Equal(first, await File.ReadAllBytesAsync(stored));
        Assert.Equal("original script", File.ReadAllText(fixture.PluginFile("AdvancedHitBar.cs.disabled")));
        Assert.False(File.Exists(fixture.PluginFile("AdvancedHitBar.cs")));

        using var repeated = await UploadAsync(client, first);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        using var repeatJson = JsonDocument.Parse(await repeated.Content.ReadAsStringAsync());
        Assert.False(repeatJson.RootElement.GetProperty("changed").GetBoolean());

        var replacement = CreateArchive("two");
        using var updated = await UploadAsync(client, replacement);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(replacement, await File.ReadAllBytesAsync(stored));
        Assert.Equal("original script", File.ReadAllText(fixture.PluginFile("AdvancedHitBar.cs.disabled")));
    }

    [Fact]
    public async Task InvalidZipAndMissingBaselineDoNotCreateStoredArchive()
    {
        using var fixture = new ArchiveFixture();
        fixture.InstallDisabled("AdvancedHitBar", "original");
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        using var invalid = await UploadAsync(client, "not a ZIP"u8.ToArray());
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var invalidJson = JsonDocument.Parse(await invalid.Content.ReadAsStringAsync());
        Assert.Equal("InvalidArchive", invalidJson.RootElement.GetProperty("code").GetString());

        using var missingBaseline = await UploadAsync(client, CreateArchive("ok"));
        Assert.Equal(HttpStatusCode.Conflict, missingBaseline.StatusCode);
        using var missingJson = JsonDocument.Parse(await missingBaseline.Content.ReadAsStringAsync());
        Assert.Equal("BaselineNotInitialized", missingJson.RootElement.GetProperty("code").GetString());
        Assert.False(File.Exists(Path.Combine(fixture.StateRoot, "uploaded-archives", "AdvancedHitBar.zip")));
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[] bytes)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("oxide/plugins/AdvancedHitBar.cs"), "path");
        form.Add(new ByteArrayContent(bytes), "file", "vendor-release.zip");
        return await client.PostAsync("/api/runtime/plugins/upload-archive", form);
    }

    private static byte[] CreateArchive(string content)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var stream = archive.CreateEntry("vendor/" + content + ".txt").Open();
            var bytes = Encoding.UTF8.GetBytes(content);
            stream.Write(bytes);
        }
        return output.ToArray();
    }

    private sealed class ArchiveFixture : IDisposable
    {
        private readonly string root = Path.Combine(
            Path.GetTempPath(), "RustServer.Plugins.ArchiveTests", Guid.NewGuid().ToString("N"));

        public string StateRoot => Path.Combine(root, "state");
        public string PluginFile(string name) => Path.Combine(root, "server", "oxide", "plugins", name);

        public void InstallDisabled(string name, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PluginFile(name + ".cs.disabled"))!);
            File.WriteAllText(PluginFile(name + ".cs.disabled"), content);
        }

        public PluginApplicationFactory CreateFactory() => new(new Dictionary<string, string?>
        {
            ["PluginManagement:StateRootPath"] = StateRoot,
            ["PluginManagement:Runtime:ServerRootPath"] = Path.Combine(root, "server"),
            ["PluginManagement:Repositories:Plugins:WorkspacePath"] = Path.Combine(root, "gitPlugins"),
            ["PluginManagement:Repositories:Configs:WorkspacePath"] = Path.Combine(root, "gitConfigs")
        });

        public void Dispose()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
