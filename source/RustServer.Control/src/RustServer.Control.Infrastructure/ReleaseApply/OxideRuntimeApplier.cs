using RustServer.Control.Application.ReleaseApply;

namespace RustServer.Control.Infrastructure.ReleaseApply;

/// <summary>Overlays Oxide files without altering persistent user and plugin state.</summary>
public sealed class OxideRuntimeApplier : IOxideRuntimeApplier
{
    private readonly ReleaseApplyOptions _options;

    public OxideRuntimeApplier(ReleaseApplyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    public Task ApplyAsync(string cleanOxideRoot, CancellationToken cancellationToken = default)
    {
        ReleaseFileSafety.RequirePlainDirectory(_options.RuntimeRoot);
        ReleaseFileSafety.RequireDisjoint(_options.RuntimeRoot, cleanOxideRoot);
        ReleaseFileSafety.RejectLinksRecursive(_options.RuntimeRoot);

        var files = ValidatePayload(cleanOxideRoot);

        foreach (var source in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relativePath = Path.GetRelativePath(cleanOxideRoot, source);
            ReleaseFileSafety.CopyRuntimeFile(source, Path.Combine(_options.RuntimeRoot, relativePath));
        }

        return Task.CompletedTask;
    }

    internal static string[] ValidatePayload(string cleanOxideRoot)
    {
        ReleaseFileSafety.RequirePlainDirectory(cleanOxideRoot);
        ReleaseFileSafety.RejectLinksRecursive(cleanOxideRoot);

        var files = Directory.GetFiles(cleanOxideRoot, "*", SearchOption.AllDirectories);
        if (files.Length == 0)
        {
            throw new InvalidDataException($"The clean Oxide source '{cleanOxideRoot}' contains no files.");
        }

        foreach (var source in files)
        {
            var relative = Path.GetRelativePath(cleanOxideRoot, source);
            var parts = relative.Split(Path.DirectorySeparatorChar);
            if (parts[0].Equals("server", StringComparison.OrdinalIgnoreCase) ||
                (parts.Length > 1 &&
                 parts[0].Equals("oxide", StringComparison.OrdinalIgnoreCase) &&
                 (parts[1].Equals("data", StringComparison.OrdinalIgnoreCase) ||
                  parts[1].Equals("config", StringComparison.OrdinalIgnoreCase) ||
                  parts[1].Equals("plugins", StringComparison.OrdinalIgnoreCase) ||
                  parts[1].Equals("lang", StringComparison.OrdinalIgnoreCase))))
            {
                throw new InvalidDataException($"Oxide source must not overwrite persistent state: '{relative}'.");
            }
        }

        return files;
    }
}
