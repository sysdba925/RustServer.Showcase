using System.Security.Cryptography;
using System.Text;

namespace RustServer.Control.Infrastructure.ReleaseApply;

/// <summary>Locates archives and per-attempt workspaces without trusting a release ID as a path.</summary>
public sealed class ReleaseApplyFileLayout
{
    private readonly ReleaseApplyOptions _options;

    public ReleaseApplyFileLayout(ReleaseApplyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _options = options;
    }

    public string CacheDirectory(string releaseId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(releaseId);

        var releaseHash = SHA256.HashData(Encoding.UTF8.GetBytes(releaseId));
        var directoryName = Convert.ToHexString(releaseHash);

        return Path.Combine(_options.CacheRoot, directoryName);
    }

    public string CachedArchive(string releaseId, string assetName)
    {
        var directory = CacheDirectory(releaseId);
        return Path.Combine(directory, assetName);
    }

    public string AttemptDirectory(Guid attemptId)
    {
        return Path.Combine(_options.WorkspaceRoot, attemptId.ToString("N"));
    }

    public string RustWorkspace(Guid attemptId)
    {
        var directory = AttemptDirectory(attemptId);
        return Path.Combine(directory, "rust");
    }

    public string OxideWorkspace(Guid attemptId)
    {
        var directory = AttemptDirectory(attemptId);
        return Path.Combine(directory, "oxide");
    }
}
