using RustServer.Control.Domain.ReleaseApply;
using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Tests;

public sealed class ProtectedPathRulesTests
{
    [Fact]
    public async Task MoreSpecificAiRuleReplacesAllGeneratedFilesWhileCfgPreservesOperatorData()
    {
        using var fixture = new Fixture();
        var root = fixture.Runtime;
        var source = fixture.Source;
        fixture.WriteSource("RustDedicated", "new build");
        fixture.WriteRuntime("RustDedicated", "old build");
        fixture.WriteRuntime("cfg/server.cfg", "operator configuration");
        fixture.WriteRuntime("cfg/custom/identity.json", "operator custom config");
        fixture.WriteRuntime("cfg/ai/obsolete.cfg", "old generated AI");

        var preservedCfg = Path.Combine(root, "cfg", "server.cfg");
        var previousTimestamp = new DateTime(2023, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(preservedCfg, previousTimestamp);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(preservedCfg, UnixFileMode.UserRead | UnixFileMode.GroupRead);
        }
        fixture.WriteSource("cfg/server.cfg", "default config should not overwrite user");
        for (var i = 0; i < 34; i++)
        {
            fixture.WriteSource($"cfg/ai/ai-{i:D2}.cfg", $"new-ai-{i:D2}");
        }

        var rules = ProtectedPathRules.Load(fixture.Policy);
        Assert.Equal(ProtectedPathAction.MergePreserveExisting, rules.Resolve("cfg/server.cfg"));
        Assert.Equal(ProtectedPathAction.ReplaceFromRust, rules.Resolve("cfg/ai/ai-00.cfg"));
        Assert.Equal(ProtectedPathAction.DenyRust, rules.Resolve("oxide/plugins/test.cs"));
        Assert.Equal(ProtectedPathAction.DenyRust, rules.Resolve("server/identity/save.sav"));

        var applier = new RustRuntimeApplier(fixture.Options);
        await applier.ValidateAsync(source);
        await applier.ApplyAsync(source);

        Assert.Equal("new build", File.ReadAllText(Path.Combine(root, "RustDedicated")));
        Assert.Equal("operator configuration", File.ReadAllText(preservedCfg));
        Assert.Equal(previousTimestamp, File.GetLastWriteTimeUtc(preservedCfg));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.GroupRead,
                File.GetUnixFileMode(preservedCfg));
        }

        Assert.Equal("operator custom config", File.ReadAllText(Path.Combine(root, "cfg/custom/identity.json")));
        Assert.False(File.Exists(Path.Combine(root, "cfg/ai/obsolete.cfg")));
        Assert.Equal(34, Directory.GetFiles(Path.Combine(root, "cfg/ai")).Length);

        for (var i = 0; i < 34; i++)
        {
            Assert.Equal($"new-ai-{i:D2}",
                File.ReadAllText(Path.Combine(root, $"cfg/ai/ai-{i:D2}.cfg")));
        }

        // Rust's own default cfg/server.cfg intentionally does not match the
        // persisted operator file; cfg/ai must match the new Rust build.
        await ReleaseInstallationVerifier.VerifyRustFilesAsync(
            root, source, rules, CancellationToken.None);
        fixture.WriteRuntime("cfg/ai/ai-00.cfg", "corrupt ai");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ReleaseInstallationVerifier.VerifyRustFilesAsync(
                root, source, rules, CancellationToken.None));
    }

    [Fact]
    public async Task ReleaseApplyVerifierUsesTheSameFileBackedPolicy()
    {
        using var fixture = new Fixture();
        var attemptId = Guid.NewGuid();
        var layout = new ReleaseApplyFileLayout(fixture.Options);
        var rust = layout.RustWorkspace(attemptId);
        var oxide = layout.OxideWorkspace(attemptId);
        Directory.CreateDirectory(rust);
        Directory.CreateDirectory(oxide);
        Directory.CreateDirectory(Path.Combine(rust, "cfg", "ai"));
        File.WriteAllText(Path.Combine(rust, "RustDedicated"), "build 987");
        File.WriteAllText(Path.Combine(rust, "cfg", "server.cfg"), "default");
        File.WriteAllText(Path.Combine(rust, "cfg", "ai", "ai.cfg"), "generated AI");
        File.WriteAllText(Path.Combine(oxide, "Oxide.Core.dll"), "oxide");
        fixture.WriteRuntime("RustDedicated", "build 987");
        fixture.WriteRuntime("cfg/server.cfg", "operator");
        fixture.WriteRuntime("cfg/ai/ai.cfg", "generated AI");
        fixture.WriteRuntime("Oxide.Core.dll", "oxide");

        var release = new ReleasePackage("release-987", "987", "oxide-1",
            new ReleaseArchive("rust.zip", new string('a', 64), 100),
            new ReleaseArchive("oxide.zip", new string('b', 64), 100));
        await new ReleaseInstallationVerifier(fixture.Options, layout)
            .VerifyAsync(release, attemptId);
        fixture.WriteRuntime("cfg/ai/ai.cfg", "corrupted");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new ReleaseInstallationVerifier(fixture.Options, layout)
                .VerifyAsync(release, attemptId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{ invalid json")]
    [InlineData("{\"version\":2,\"rules\":[{\"path\":\"cfg/\",\"action\":\"merge-preserve-existing\"}]}")]
    [InlineData("{\"version\":1,\"rules\":[{\"path\":\"../cfg/\",\"action\":\"replace-from-rust\"}]}")]
    [InlineData("{\"version\":1,\"rules\":[{\"path\":\"cfg/\",\"action\":\"not-a-rule\"}]}")]
    [InlineData("{\"version\":1,\"rules\":[{\"path\":\"cfg/\",\"action\":\"merge-preserve-existing\"},{\"path\":\"CFG/\",\"action\":\"replace-from-rust\"}]}")]
    [InlineData("{\"version\":1,\"rules\":[{\"path\":\"server/\",\"action\":\"replace-from-rust\"}]}")]
    [InlineData("{\"version\":1,\"rules\":[{\"path\":\"oxide/custom/\",\"action\":\"merge-preserve-existing\"}]}")]
    [InlineData("{\"version\":1,\"rules\":[{\"path\":\"cfg/\",\"action\":\"merge-preserve-existing\",\"ignored\":1}]}")]
    public async Task InvalidOrMissingPolicyRejectsBeforeAnyRuntimeWrite(string? json)
    {
        using var fixture = new Fixture();
        fixture.WriteSource("RustDedicated", "new version");
        fixture.WriteRuntime("RustDedicated", "old version");
        fixture.WriteRuntime("cfg/operator.txt", "keep");
        if (json is null)
        {
            File.Delete(fixture.Policy);
        }
        else
        {
            File.WriteAllText(fixture.Policy, json);
        }

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new RustRuntimeApplier(fixture.Options).ApplyAsync(fixture.Source));
        Assert.Equal("old version", File.ReadAllText(Path.Combine(fixture.Runtime, "RustDedicated")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(fixture.Runtime, "cfg/operator.txt")));
    }

    [Theory]
    [InlineData("server/identity/world.sav")]
    [InlineData("oxide/plugins/custom.cs")]
    public async Task MandatoryDeniedSourcesBlockBeforeOtherFilesChange(string denied)
    {
        using var fixture = new Fixture();
        File.WriteAllText(fixture.Policy,
            "{\"version\":1,\"rules\":[{\"path\":\"cfg/\",\"action\":\"merge-preserve-existing\"}]}");
        fixture.WriteSource("RustDedicated", "new version");
        fixture.WriteSource(denied, "untrusted source");
        fixture.WriteRuntime("RustDedicated", "old version");

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new RustRuntimeApplier(fixture.Options).ApplyAsync(fixture.Source));
        Assert.Equal("old version", File.ReadAllText(Path.Combine(fixture.Runtime, "RustDedicated")));
        Assert.False(File.Exists(Path.Combine(fixture.Runtime, denied)));
    }

    [Fact]
    public async Task UnsafeTargetLinksAndConflictingPathsAreRejectedBeforeAnyWrite()
    {
        using var fixture = new Fixture();
        fixture.WriteSource("RustDedicated", "new version");
        fixture.WriteSource("cfg/ai/new.cfg", "new AI");
        fixture.WriteRuntime("RustDedicated", "old version");
        fixture.WriteRuntime("cfg/server.cfg", "operator");
        // Source path is a directory; Runtime must not have a file at that path.
        fixture.WriteRuntime("cfg/ai", "conflicting file");

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new RustRuntimeApplier(fixture.Options).ApplyAsync(fixture.Source));
        Assert.Equal("old version", File.ReadAllText(Path.Combine(fixture.Runtime, "RustDedicated")));
        Assert.Equal("operator", File.ReadAllText(Path.Combine(fixture.Runtime, "cfg/server.cfg")));
    }

    [Fact]
    public async Task MissingCfgInSourceDoesNotTouchExistingCfgOrProtectedDirectories()
    {
        using var fixture = new Fixture();
        fixture.WriteSource("RustDedicated", "new version");
        fixture.WriteRuntime("cfg/server.cfg", "operator");
        fixture.WriteRuntime("cfg/ai/custom.cfg", "old generated file");
        fixture.WriteRuntime("server/identity/world.sav", "world");
        fixture.WriteRuntime("oxide/plugins/custom.cs", "plugin");

        await new RustRuntimeApplier(fixture.Options).ApplyAsync(fixture.Source);
        Assert.Equal("operator", File.ReadAllText(Path.Combine(fixture.Runtime, "cfg/server.cfg")));
        Assert.Equal("old generated file", File.ReadAllText(Path.Combine(fixture.Runtime, "cfg/ai/custom.cfg")));
        Assert.Equal("world", File.ReadAllText(Path.Combine(fixture.Runtime, "server/identity/world.sav")));
        Assert.Equal("plugin", File.ReadAllText(Path.Combine(fixture.Runtime, "oxide/plugins/custom.cs")));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(), "protected-paths-tests-" + Guid.NewGuid().ToString("N"));

        public string Source => Path.Combine(_root, "clean");
        public string Runtime => Path.Combine(_root, "runtime");
        public string Policy => Path.Combine(_root, "protected-paths.json");
        public ReleaseApplyOptions Options { get; }

        public Fixture()
        {
            Directory.CreateDirectory(Source);
            Directory.CreateDirectory(Runtime);
            Directory.CreateDirectory(Path.Combine(_root, "workspaces"));
            File.WriteAllText(Policy, """
                {
                  "version": 1,
                  "rules": [
                    { "path": "server/", "action": "deny-rust" },
                    { "path": "oxide/", "action": "deny-rust" },
                    { "path": "cfg/", "action": "merge-preserve-existing" },
                    { "path": "cfg/ai/", "action": "replace-from-rust" }
                  ]
                }
                """);
            Options = new ReleaseApplyOptions
            {
                RuntimeRoot = Runtime,
                ProtectedPathsFile = Policy,
                WorkspaceRoot = Path.Combine(_root, "workspaces")
            };
        }

        public void WriteSource(string relative, string content) => Write(Source, relative, content);
        public void WriteRuntime(string relative, string content) => Write(Runtime, relative, content);

        private static void Write(string root, string relative, string content)
        {
            var target = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, content);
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
