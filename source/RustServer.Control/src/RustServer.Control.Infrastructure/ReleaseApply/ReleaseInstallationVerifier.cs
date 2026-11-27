using System.Security.Cryptography;
using RustServer.Control.Application.ReleaseApply;
using RustServer.Control.Domain.ReleaseApply;

namespace RustServer.Control.Infrastructure.ReleaseApply;

/// <summary>
/// Verifies materialized Rust files except Oxide overrides, then verifies all Oxide files.
/// The check uses the attempt-specific clean workspaces, not a self-written version marker.
/// </summary>
public sealed class ReleaseInstallationVerifier : IReleaseInstallationVerifier
{
    private readonly ReleaseApplyOptions _options;
    private readonly ReleaseApplyFileLayout _layout;

    public ReleaseInstallationVerifier(
        ReleaseApplyOptions options,
        ReleaseApplyFileLayout layout)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(layout);

        _options = options;
        _layout = layout;
    }

    public async Task VerifyAsync(
        ReleasePackage release,
        Guid attemptId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(release);

        var rustDirectory = _layout.RustWorkspace(attemptId);
        var oxideDirectory = _layout.OxideWorkspace(attemptId);

        ReleaseFileSafety.RequirePlainDirectory(rustDirectory);
        ReleaseFileSafety.RequirePlainDirectory(oxideDirectory);

        var rules = ProtectedPathRules.Load(_options.ProtectedPathsFile);
        await VerifyFilesAsync(
            _options.RuntimeRoot, rustDirectory, oxideDirectory, cancellationToken, rules);
    }

    /// <summary>Verify only the applied Oxide files against the clean Oxide workspace.</summary>
    public static async Task VerifyOxideFilesAsync(
        string runtimeRoot, string oxideRoot, CancellationToken cancellationToken)
    {
        ReleaseFileSafety.RequirePlainDirectory(runtimeRoot);
        ReleaseFileSafety.RejectLinksRecursive(oxideRoot);
        foreach (var source in Directory.EnumerateFiles(oxideRoot, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await VerifyOneAsync(source,
                Path.Combine(runtimeRoot, Path.GetRelativePath(oxideRoot, source)), cancellationToken);
        }
    }

    /// <summary>Verify Runtime matches an applied Rust-only workspace, with no Oxide override yet.</summary>
    public static Task VerifyRustFilesAsync(
        string runtimeRoot, string rustRoot, CancellationToken cancellationToken) =>
        VerifyFilesAsync(runtimeRoot, rustRoot, null, cancellationToken);

    /// <summary>Apply the same mandatory and configured Rust ownership policy used for writes.</summary>
    public static Task VerifyRustFilesAsync(
        string runtimeRoot, string rustRoot, ProtectedPathRules rules,
        CancellationToken cancellationToken) =>
        VerifyFilesAsync(runtimeRoot, rustRoot, null, cancellationToken, rules);

    public static async Task VerifyFilesAsync(
        string runtimeRoot,
        string rustRoot,
        string? oxideRoot,
        CancellationToken cancellationToken,
        ProtectedPathRules? rules = null)
    {
        ReleaseFileSafety.RequirePlainDirectory(runtimeRoot);
        ReleaseFileSafety.RequirePlainDirectory(rustRoot);

        var oxideFiles = oxideRoot is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : Directory.EnumerateFiles(oxideRoot, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(oxideRoot, path))
                .ToHashSet(StringComparer.Ordinal);

        foreach (var source in Directory.EnumerateFiles(rustRoot, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var relativePath = Path.GetRelativePath(rustRoot, source);

            if (rules?.Resolve(relativePath) == ProtectedPathAction.DenyRust)
            {
                throw new InvalidDataException(
                    $"Rust source contains forbidden Protected Paths entry '{relativePath}'.");
            }

            if (!oxideFiles.Contains(relativePath))
            {
                var destination = Path.Combine(runtimeRoot, relativePath);
                if (rules?.Resolve(relativePath) == ProtectedPathAction.MergePreserveExisting)
                {
                    // These files may intentionally differ from the Rust archive.
                    // They still must be present and cannot be redirected via symlinks.
                    if (!File.Exists(destination))
                    {
                        throw new InvalidDataException(
                            $"Preserved Runtime file '{destination}' is missing.");
                    }

                    ReleaseFileSafety.RejectLink(destination);
                }
                else
                {
                    await VerifyOneAsync(source, destination, cancellationToken);
                }
            }
        }

        if (oxideRoot is null)
        {
            return;
        }

        foreach (var source in Directory.EnumerateFiles(oxideRoot, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var relativePath = Path.GetRelativePath(oxideRoot, source);
            var destination = Path.Combine(runtimeRoot, relativePath);
            await VerifyOneAsync(source, destination, cancellationToken);
        }
    }

    private static async Task VerifyOneAsync(
        string source,
        string destination,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(destination))
        {
            throw new InvalidDataException(
                $"Release Apply verification failed: Runtime file '{destination}' is missing (source '{source}').");
        }

        var sourceLength = new FileInfo(source).Length;
        var runtimeLength = new FileInfo(destination).Length;

        if (sourceLength != runtimeLength)
        {
            throw new InvalidDataException(
                $"Release Apply verification failed: file '{destination}' has {runtimeLength} bytes, " +
                $"expected {sourceLength} bytes from '{source}'.");
        }

        await using var sourceStream = File.OpenRead(source);
        await using var runtimeStream = File.OpenRead(destination);

        var sourceHash = await SHA256.HashDataAsync(sourceStream, cancellationToken);
        var runtimeHash = await SHA256.HashDataAsync(runtimeStream, cancellationToken);

        if (!sourceHash.AsSpan().SequenceEqual(runtimeHash))
        {
            throw new InvalidDataException(
                $"Release Apply verification failed: '{destination}' differs from '{source}' (SHA-256 mismatch).");
        }
    }
}
