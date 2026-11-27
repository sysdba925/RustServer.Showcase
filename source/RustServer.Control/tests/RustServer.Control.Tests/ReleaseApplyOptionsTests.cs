using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Tests;

public sealed class ReleaseApplyOptionsTests
{
    [Fact]
    public void OptionsComeOnlyFromExplicitEnvironmentVariables()
    {
        var prefix = Path.Combine(Path.GetTempPath(), "release-options-" + Guid.NewGuid().ToString("N"));
        var vars = new Dictionary<string, string>
        {
            ["RUSTSERVER_RELEASE_APPLY_REPOSITORY"] = "example/releases",
            ["RUSTSERVER_RELEASE_APPLY_RUNTIME_ROOT"] = Path.Combine(prefix, "runtime"),
            ["RUSTSERVER_RELEASE_APPLY_PROTECTED_PATHS_FILE"] = Path.Combine(prefix, "protected-paths.json"),
            ["RUSTSERVER_RELEASE_APPLY_CACHE_ROOT"] = Path.Combine(prefix, "cache"),
            ["RUSTSERVER_RELEASE_APPLY_WORKSPACE_ROOT"] = Path.Combine(prefix, "workspace"),
            ["RUSTSERVER_RELEASE_APPLY_STATE_ROOT"] = Path.Combine(prefix, "state"),
            ["RUSTSERVER_RELEASE_APPLY_RUST_ASSET"] = "vanilla-rust.zip",
            ["RUSTSERVER_RELEASE_APPLY_FORMAT_VERSION"] = "2"
        };

        var options = ReleaseApplyOptions.FromEnvironment(
            key => vars.GetValueOrDefault(key));

        options.Validate();
        Assert.Equal("vanilla-rust.zip", options.RustAsset);
        Assert.Equal("oxide.zip", options.OxideAsset);
        Assert.Equal(2, options.FormatVersion);
        Assert.Equal("GitHub", options.Provider);
        Assert.Equal(vars["RUSTSERVER_RELEASE_APPLY_RUNTIME_ROOT"], options.RuntimeRoot);
        Assert.Equal(vars["RUSTSERVER_RELEASE_APPLY_PROTECTED_PATHS_FILE"], options.ProtectedPathsFile);
    }

    [Fact]
    public void MissingDirectoriesAreNeverGuessed()
    {
        var options = ReleaseApplyOptions.FromEnvironment(_ => null);

        Assert.Equal(string.Empty, options.RuntimeRoot);
        Assert.Equal(string.Empty, options.CacheRoot);
        Assert.Equal(string.Empty, options.WorkspaceRoot);
        Assert.Equal(string.Empty, options.StateRoot);
        Assert.Equal(string.Empty, options.ProtectedPathsFile);
        Assert.Throws<ArgumentException>(() => options.Validate());
    }

    [Fact]
    public void NestedOrOverlappingRuntimeAndCacheAreRejected()
    {
        var prefix = Path.Combine(Path.GetTempPath(), "release-options-" + Guid.NewGuid().ToString("N"));
        var options = new ReleaseApplyOptions
        {
            Repository = "example/releases",
            RuntimeRoot = Path.Combine(prefix, "runtime"),
            CacheRoot = Path.Combine(prefix, "runtime", "cache"),
            WorkspaceRoot = Path.Combine(prefix, "workspace"),
            StateRoot = Path.Combine(prefix, "state")
        };

        Assert.Throws<ArgumentException>(() => options.Validate());
    }
}
