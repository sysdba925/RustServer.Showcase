using RustServer.Control.Application.Processes;
using RustServer.Control.Infrastructure.ReleaseApply;
using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Tests;

internal sealed class ManualUpdateTestFixture : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "manual-deployment-" + Guid.NewGuid().ToString("N"));

    public string RuntimeRoot { get; }
    public string WorkspaceRoot { get; }
    public ReleaseApplyOptions ReleaseOptions { get; }

    public ManualUpdateTestFixture()
    {
        RuntimeRoot = Path.Combine(_root, "runtime");
        WorkspaceRoot = Path.Combine(_root, "workspace");
        Directory.CreateDirectory(RuntimeRoot);
        Directory.CreateDirectory(WorkspaceRoot);
        ReleaseOptions = new ReleaseApplyOptions
        {
            RuntimeRoot = RuntimeRoot,
            WorkspaceRoot = WorkspaceRoot,
            ProtectedPathsFile = ProtectedPathsTestPolicy.Create(_root)
        };
    }

    public RustServerUpdater CreateRustUpdater(IProcessExecutor executor) =>
        new(
            executor,
            new RustServerUpdateOptions { SteamCmdComposePath = "C:\\steamcmd\\compose.yml" },
            new OxideUpdateOptions { OxideComposePath = "C:\\oxide\\compose.yml" },
            ReleaseOptions,
            new RustRuntimeApplier(ReleaseOptions),
            new OxideRuntimeApplier(ReleaseOptions));

    public OxideUpdater CreateOxideUpdater(IProcessExecutor executor) =>
        new(
            executor,
            new OxideUpdateOptions { OxideComposePath = "C:\\oxide\\compose.yml" },
            ReleaseOptions,
            new OxideRuntimeApplier(ReleaseOptions));

    public void AssertStagingClean()
    {
        var parent = Path.Combine(WorkspaceRoot, "manual-updates");
        Assert.True(Directory.Exists(parent));
        Assert.Empty(Directory.GetFileSystemEntries(parent));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

}

internal sealed class DelegatingProcessExecutor(
    Func<ProcessExecutionRequest, CancellationToken, Task<ProcessExecutionResult>> execute) : IProcessExecutor
{
    public List<ProcessExecutionRequest> Requests { get; } = [];
    public CancellationToken LastToken { get; private set; }

    public Task<ProcessExecutionResult> ExecuteAsync(
        ProcessExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        LastToken = cancellationToken;
        return execute(request, cancellationToken);
    }

    public static string StagingPath(ProcessExecutionRequest request) =>
        request.EnvironmentVariables!["RUST_SERVER_PATH"];
}
