using RustServer.Control.Application.Servers;
using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Application.ReleaseApply;

/// <summary>Supplies concrete states with the ports they need to execute their own behavior.</summary>
public sealed class ReleaseApplyContext
{
    private readonly IReleaseRemoteStorage _remote;
    private readonly IReleaseArchiveCache _cache;
    private readonly IReleaseWorkspace _workspace;
    private readonly IRustRuntimeApplier _rustApplier;
    private readonly IOxideRuntimeApplier _oxideApplier;
    private readonly IReleaseInstallationVerifier _verifier;
    private readonly IReleaseApplyCommitter _committer;
    private readonly IServerControl _server;

    public ReleaseApplyContext(
        IReleaseRemoteStorage remote,
        IReleaseArchiveCache cache,
        IReleaseWorkspace workspace,
        IRustRuntimeApplier rustApplier,
        IOxideRuntimeApplier oxideApplier,
        IReleaseInstallationVerifier verifier,
        IReleaseApplyCommitter committer,
        IServerControl server)
    {
        ArgumentNullException.ThrowIfNull(remote);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(rustApplier);
        ArgumentNullException.ThrowIfNull(oxideApplier);
        ArgumentNullException.ThrowIfNull(verifier);
        ArgumentNullException.ThrowIfNull(committer);
        ArgumentNullException.ThrowIfNull(server);

        _remote = remote;
        _cache = cache;
        _workspace = workspace;
        _rustApplier = rustApplier;
        _oxideApplier = oxideApplier;
        _verifier = verifier;
        _committer = committer;
        _server = server;
    }

    public IReleaseRemoteStorage Remote => _remote;
    public IReleaseArchiveCache Cache => _cache;
    public IReleaseWorkspace Workspace => _workspace;
    public IRustRuntimeApplier RustApplier => _rustApplier;
    public IOxideRuntimeApplier OxideApplier => _oxideApplier;
    public IReleaseInstallationVerifier Verifier => _verifier;
    public IReleaseApplyCommitter Committer => _committer;

    /// <summary>Called under the shared mutation lock before any Runtime file changes.</summary>
    public async Task EnsureServerStoppedAsync(CancellationToken cancellationToken = default)
    {
        var serverStatus = await _server.GetStatusAsync(cancellationToken);

        if (serverStatus.IsRunning)
        {
            throw new ReleaseApplyTransitionException(
                "Rust server is running. Stop it before applying a published Rust/Oxide release.");
        }
    }
}
