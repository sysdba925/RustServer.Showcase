using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Tests;

public sealed class ReleaseRuntimeApplierTests
{
    [Fact]
    public async Task RustDedicatedIsExecutableAfterFirstAndRepeatedApply()
    {
        if (OperatingSystem.IsWindows())
            return;

        using var fixture = new TreeFixture();
        var clean = fixture.PathFor("clean");
        var runtime = fixture.PathFor("runtime");
        var source = Path.Combine(clean, "RustDedicated");
        var destination = Path.Combine(runtime, "RustDedicated");
        var otherSource = Path.Combine(clean, "data.txt");
        var otherDestination = Path.Combine(runtime, "data.txt");
        const UnixFileMode originalMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        const UnixFileMode executeBits = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

        File.WriteAllText(source, "first binary");
        File.WriteAllText(otherSource, "data");
        File.SetUnixFileMode(source, originalMode);
        File.SetUnixFileMode(otherSource, originalMode);
        var applier = new RustRuntimeApplier(new ReleaseApplyOptions { RuntimeRoot = runtime, ProtectedPathsFile = fixture.PolicyFile });

        await applier.ApplyAsync(clean);

        Assert.Equal(originalMode | UnixFileMode.GroupWrite | executeBits, File.GetUnixFileMode(destination));
        Assert.Equal(originalMode | UnixFileMode.GroupWrite, File.GetUnixFileMode(otherDestination));

        File.WriteAllText(source, "second binary");
        File.SetUnixFileMode(destination, originalMode);
        await applier.ApplyAsync(clean);

        Assert.Equal("second binary", File.ReadAllText(destination));
        Assert.Equal(originalMode | UnixFileMode.GroupWrite | executeBits, File.GetUnixFileMode(destination));
        Assert.Equal(originalMode | UnixFileMode.GroupWrite, File.GetUnixFileMode(otherDestination));
    }

    [Fact]
    public async Task RustReplacesOnlyCleanTopLevelDirectoriesAndRootFiles()
    {
        using var fixture = new TreeFixture();
        var clean = fixture.PathFor("clean");
        var runtime = fixture.PathFor("runtime");
        Directory.CreateDirectory(Path.Combine(clean, "RustDedicated_Data"));
        File.WriteAllText(Path.Combine(clean, "RustDedicated_Data", "new.dat"), "updated");
        File.WriteAllText(Path.Combine(clean, "RustDedicated"), "new binary");

        Directory.CreateDirectory(Path.Combine(runtime, "RustDedicated_Data"));
        File.WriteAllText(Path.Combine(runtime, "RustDedicated_Data", "old.dat"), "removed");
        Directory.CreateDirectory(Path.Combine(runtime, "server", "identity"));
        File.WriteAllText(Path.Combine(runtime, "server", "identity", "world.sav"), "preserved");
        File.WriteAllText(Path.Combine(runtime, "custom.txt"), "preserved");

        await new RustRuntimeApplier(new ReleaseApplyOptions { RuntimeRoot = runtime, ProtectedPathsFile = fixture.PolicyFile }).ApplyAsync(clean);

        Assert.False(File.Exists(Path.Combine(runtime, "RustDedicated_Data", "old.dat")));
        Assert.Equal("updated", File.ReadAllText(Path.Combine(runtime, "RustDedicated_Data", "new.dat")));
        Assert.Equal("new binary", File.ReadAllText(Path.Combine(runtime, "RustDedicated")));
        Assert.Equal("preserved", File.ReadAllText(Path.Combine(runtime, "server", "identity", "world.sav")));
        Assert.Equal("preserved", File.ReadAllText(Path.Combine(runtime, "custom.txt")));
    }

    [Fact]
    public async Task SourceDirectoryReplacesMatchingRuntimeDirectoryButPreservesOtherRoots()
    {
        using var fixture = new TreeFixture();
        var clean = fixture.PathFor("clean");
        var runtime = fixture.PathFor("runtime");

        Directory.CreateDirectory(Path.Combine(clean, "RustDedicated_Data"));
        File.WriteAllText(Path.Combine(clean, "RustDedicated_Data", "new.cfg"), "clean");

        Directory.CreateDirectory(Path.Combine(runtime, "RustDedicated_Data"));
        File.WriteAllText(Path.Combine(runtime, "RustDedicated_Data", "old.cfg"), "remove");

        Directory.CreateDirectory(Path.Combine(runtime, "server", "identity"));
        File.WriteAllText(Path.Combine(runtime, "server", "identity", "world.sav"), "keep");

        await new RustRuntimeApplier(new ReleaseApplyOptions { RuntimeRoot = runtime, ProtectedPathsFile = fixture.PolicyFile }).ApplyAsync(clean);

        Assert.False(File.Exists(Path.Combine(runtime, "RustDedicated_Data", "old.cfg")));
        Assert.Equal("clean", File.ReadAllText(Path.Combine(runtime, "RustDedicated_Data", "new.cfg")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(runtime, "server", "identity", "world.sav")));
    }

    [Fact]
    public async Task RepeatingRustApplyRemovesObsoleteNestedFilesFromReplacedRoot()
    {
        using var fixture = new TreeFixture();
        var clean = fixture.PathFor("clean");
        var runtime = fixture.PathFor("runtime");
        var cleanManaged = Path.Combine(clean, "RustDedicated_Data", "Managed");
        var runtimeManaged = Path.Combine(runtime, "RustDedicated_Data", "Managed");
        Directory.CreateDirectory(cleanManaged);
        File.WriteAllText(Path.Combine(cleanManaged, "Assembly-CSharp.dll"), "version 1");

        var unrelatedRoot = Path.Combine(runtime, "server", "identity");
        Directory.CreateDirectory(unrelatedRoot);
        File.WriteAllText(Path.Combine(unrelatedRoot, "world.sav"), "keep");
        var applier = new RustRuntimeApplier(new ReleaseApplyOptions { RuntimeRoot = runtime, ProtectedPathsFile = fixture.PolicyFile });

        await applier.ApplyAsync(clean);
        File.WriteAllText(Path.Combine(runtimeManaged, "obsolete.dll"), "old version");

        File.WriteAllText(Path.Combine(cleanManaged, "Assembly-CSharp.dll"), "version 2");
        await applier.ApplyAsync(clean);

        Assert.False(File.Exists(Path.Combine(runtimeManaged, "obsolete.dll")));
        Assert.Equal("version 2", File.ReadAllText(Path.Combine(runtimeManaged, "Assembly-CSharp.dll")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(unrelatedRoot, "world.sav")));
    }

    [Fact]
    public async Task OxideOverlaysWithoutDeletingRustOrPlugins()
    {
        using var fixture = new TreeFixture();
        var oxide = fixture.PathFor("oxide");
        var runtime = fixture.PathFor("runtime");
        Directory.CreateDirectory(Path.Combine(oxide, "RustDedicated_Data"));
        File.WriteAllText(Path.Combine(oxide, "RustDedicated_Data", "oxide.dll"), "new oxide");

        Directory.CreateDirectory(Path.Combine(runtime, "RustDedicated_Data"));
        File.WriteAllText(Path.Combine(runtime, "RustDedicated_Data", "oxide.dll"), "old oxide");
        File.WriteAllText(Path.Combine(runtime, "RustDedicated_Data", "rust.dat"), "rust");
        Directory.CreateDirectory(Path.Combine(runtime, "server"));
        File.WriteAllText(Path.Combine(runtime, "server", "world.sav"), "keep");

        await new OxideRuntimeApplier(new ReleaseApplyOptions { RuntimeRoot = runtime, ProtectedPathsFile = fixture.PolicyFile }).ApplyAsync(oxide);

        Assert.Equal("new oxide", File.ReadAllText(Path.Combine(runtime, "RustDedicated_Data", "oxide.dll")));
        Assert.Equal("rust", File.ReadAllText(Path.Combine(runtime, "RustDedicated_Data", "rust.dat")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(runtime, "server", "world.sav")));
    }

    [Fact]
    public async Task VerificationDetectsRuntimeFileCorruption()
    {
        using var fixture = new TreeFixture();
        var rust = fixture.PathFor("rust");
        var oxide = fixture.PathFor("oxide");
        var runtime = fixture.PathFor("runtime");
        File.WriteAllText(Path.Combine(rust, "RustDedicated"), "binary");
        File.WriteAllText(Path.Combine(oxide, "oxide.dll"), "oxide");
        File.WriteAllText(Path.Combine(runtime, "RustDedicated"), "binary");
        File.WriteAllText(Path.Combine(runtime, "oxide.dll"), "oxide");

        await ReleaseInstallationVerifier.VerifyFilesAsync(runtime, rust, oxide, CancellationToken.None);

        File.WriteAllText(Path.Combine(runtime, "RustDedicated"), "BROKEN");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ReleaseInstallationVerifier.VerifyFilesAsync(runtime, rust, oxide, CancellationToken.None));
    }


    [Fact]
    public async Task RustReplacesReadOnlyExistingFileUsingWritableParentDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new TreeFixture();
        var clean = fixture.PathFor("clean");
        var runtime = fixture.PathFor("runtime");
        var sourceDirectory = Path.Combine(clean, "RustDedicated_Data", "Managed");
        var targetDirectory = Path.Combine(runtime, "RustDedicated_Data", "Managed");
        Directory.CreateDirectory(sourceDirectory);
        Directory.CreateDirectory(targetDirectory);
        var destination = Path.Combine(targetDirectory, "Facepunch.Sqlite.dll");
        File.WriteAllText(Path.Combine(sourceDirectory, "Facepunch.Sqlite.dll"), "updated");
        File.WriteAllText(destination, "locked");
        File.SetUnixFileMode(destination, UnixFileMode.UserRead | UnixFileMode.GroupRead);

        await new RustRuntimeApplier(new ReleaseApplyOptions { RuntimeRoot = runtime, ProtectedPathsFile = fixture.PolicyFile }).ApplyAsync(clean);

        Assert.Equal("updated", File.ReadAllText(destination));
        Assert.True(File.GetUnixFileMode(destination).HasFlag(UnixFileMode.UserWrite));
        Assert.True(File.GetUnixFileMode(destination).HasFlag(UnixFileMode.GroupWrite));
    }

    [Fact]
    public async Task OxideReplacesReadOnlyExistingFileUsingWritableParentDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new TreeFixture();
        var source = fixture.PathFor("oxide");
        var runtime = fixture.PathFor("runtime");
        var destination = Path.Combine(runtime, "Oxide.Core.dll");
        File.WriteAllText(Path.Combine(source, "Oxide.Core.dll"), "new");
        File.WriteAllText(destination, "old");
        File.SetUnixFileMode(destination, UnixFileMode.UserRead);

        await new OxideRuntimeApplier(new ReleaseApplyOptions { RuntimeRoot = runtime, ProtectedPathsFile = fixture.PolicyFile }).ApplyAsync(source);

        Assert.Equal("new", File.ReadAllText(destination));
        Assert.True(File.GetUnixFileMode(destination).HasFlag(UnixFileMode.UserWrite));
    }

    [Fact]
    public async Task RustRejectsPersistentSourceBeforeChangingRuntime()
    {
        using var fixture = new TreeFixture();
        var clean = fixture.PathFor("clean");
        var runtime = fixture.PathFor("runtime");
        Directory.CreateDirectory(Path.Combine(clean, "server"));
        File.WriteAllText(Path.Combine(clean, "server", "identity.sav"), "bad");
        File.WriteAllText(Path.Combine(clean, "RustDedicated"), "new");
        File.WriteAllText(Path.Combine(runtime, "RustDedicated"), "old");

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new RustRuntimeApplier(new ReleaseApplyOptions { RuntimeRoot = runtime, ProtectedPathsFile = fixture.PolicyFile }).ApplyAsync(clean));

        Assert.Equal("old", File.ReadAllText(Path.Combine(runtime, "RustDedicated")));
    }

    [Fact]
    public async Task OxideRejectsPersistentSourceBeforeChangingRuntime()
    {
        using var fixture = new TreeFixture();
        var oxide = fixture.PathFor("oxide");
        var runtime = fixture.PathFor("runtime");
        var plugin = Path.Combine(oxide, "oxide", "plugins");
        Directory.CreateDirectory(plugin);
        File.WriteAllText(Path.Combine(plugin, "custom.cs"), "bad");
        File.WriteAllText(Path.Combine(oxide, "Oxide.Core.dll"), "new");
        File.WriteAllText(Path.Combine(runtime, "Oxide.Core.dll"), "old");

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new OxideRuntimeApplier(new ReleaseApplyOptions { RuntimeRoot = runtime, ProtectedPathsFile = fixture.PolicyFile }).ApplyAsync(oxide));

        Assert.Equal("old", File.ReadAllText(Path.Combine(runtime, "Oxide.Core.dll")));
    }

    [Fact]
    public async Task InitialInstallAndPublishedReleaseApplyPreserveStateAndOxide()
    {
        using var fixture = new TreeFixture();
        var rust = fixture.PathFor("rust");
        var oxide = fixture.PathFor("oxide");
        var runtime = fixture.PathFor("runtime");
        var rustManaged = Path.Combine(rust, "RustDedicated_Data", "Managed");
        var oxideManaged = Path.Combine(oxide, "RustDedicated_Data", "Managed");
        Directory.CreateDirectory(rustManaged);
        Directory.CreateDirectory(oxideManaged);
        File.WriteAllText(Path.Combine(rustManaged, "Assembly-CSharp.dll"), "rust");
        File.WriteAllText(Path.Combine(oxideManaged, "Assembly-CSharp.dll"), "oxide patched");
        File.WriteAllText(Path.Combine(oxideManaged, "Oxide.Core.dll"), "oxide core");

        var rustApplier = new RustRuntimeApplier(new ReleaseApplyOptions { RuntimeRoot = runtime, ProtectedPathsFile = fixture.PolicyFile });
        var oxideApplier = new OxideRuntimeApplier(new ReleaseApplyOptions { RuntimeRoot = runtime, ProtectedPathsFile = fixture.PolicyFile });
        await rustApplier.ApplyAsync(rust);
        await oxideApplier.ApplyAsync(oxide);

        var save = Path.Combine(runtime, "server", "identity", "world.sav");
        var config = Path.Combine(runtime, "oxide", "config", "custom.json");
        Directory.CreateDirectory(Path.GetDirectoryName(save)!);
        Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        File.WriteAllText(save, "world");
        File.WriteAllText(config, "configuration");

        await rustApplier.ApplyAsync(rust);
        await oxideApplier.ApplyAsync(oxide);
        await ReleaseInstallationVerifier.VerifyFilesAsync(runtime, rust, oxide, CancellationToken.None);

        Assert.Equal("oxide patched", File.ReadAllText(Path.Combine(runtime, "RustDedicated_Data", "Managed", "Assembly-CSharp.dll")));
        Assert.Equal("world", File.ReadAllText(save));
        Assert.Equal("configuration", File.ReadAllText(config));
    }

    private sealed class TreeFixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "release-applier-" + Guid.NewGuid().ToString("N"));

        public TreeFixture()
        {
            Directory.CreateDirectory(_root);
            File.WriteAllText(PolicyFile, """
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
        }

        public string PolicyFile => Path.Combine(_root, "protected-paths.json");

        public string PathFor(string name)
        {
            var path = Path.Combine(_root, name);
            Directory.CreateDirectory(path);
            return path;
        }

        public void Dispose()
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
    }
}
