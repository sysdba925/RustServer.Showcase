using RustServer.Control.Infrastructure.ReleaseApply;

namespace RustServer.Control.Infrastructure.Servers;

/// <summary>Private per-operation Docker staging, never mounted over live Runtime.</summary>
internal sealed class ManualUpdateStagingDirectory : IDisposable
{
    public string Path { get; }

    public ManualUpdateStagingDirectory(ReleaseApplyOptions options, string kind)
    {
        ArgumentNullException.ThrowIfNull(options);
        ReleaseFileSafety.RequirePlainDirectory(options.WorkspaceRoot);
        ReleaseFileSafety.RequireDisjoint(options.WorkspaceRoot, options.RuntimeRoot);

        var parent = System.IO.Path.Combine(options.WorkspaceRoot, "manual-updates");
        Directory.CreateDirectory(parent);
        ReleaseFileSafety.RequirePlainDirectory(parent);

        Path = System.IO.Path.Combine(parent, kind + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);

        if (!OperatingSystem.IsWindows())
        {
            // UID 1000 (SteamCMD) and root (Oxide) write only within this private mount.
            // Setgid makes new entries inherit rustserver's GID; container scripts use
            // umask 0002 and restore group-write on staging directories before exit.
            File.SetUnixFileMode(Path,
                UnixFileMode.SetGroup |
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute);
        }
    }

    /// <summary>
    /// Makes only a per-operation Rust workspace writable by the SteamCMD container,
    /// while preserving group access for the rustserver service and rejecting links.
    /// The container's UID-specific ACL is applied separately before Docker runs.
    /// </summary>
    internal static void PrepareSteamCmdWorkspace(ReleaseApplyOptions options, string workspace)
    {
        ArgumentNullException.ThrowIfNull(options);
        var full = System.IO.Path.GetFullPath(workspace);
        var parent = System.IO.Path.GetDirectoryName(full)!;
        var operationId = System.IO.Path.GetFileName(parent);
        if (System.IO.Path.GetFileName(full) != "rust" ||
            !Guid.TryParseExact(operationId, "N", out _) ||
            !string.Equals(System.IO.Path.GetDirectoryName(parent),
                System.IO.Path.GetFullPath(options.WorkspaceRoot),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidDataException("SteamCMD access may only be prepared for an operation-specific Rust workspace.");
        }

        ReleaseFileSafety.RequireDisjoint(full, options.RuntimeRoot);
        ReleaseFileSafety.RejectLinksRecursive(full);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // Source extraction under UMask=0027 produces group-read-only files.
        // Keep existing executable bits and grant the service group write access
        // before SteamCMD can replace anything. Setgid ensures new entries inherit
        // the rustserver group. The container script restores g+rwX on exit.
        foreach (var directory in Directory.EnumerateDirectories(full, "*",
                     SearchOption.AllDirectories).Prepend(full))
        {
            var mode = File.GetUnixFileMode(directory);
            File.SetUnixFileMode(directory, mode |
                UnixFileMode.SetGroup |
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute);
        }

        foreach (var file in Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories))
        {
            var mode = File.GetUnixFileMode(file);
            File.SetUnixFileMode(file, mode |
                UnixFileMode.UserRead | UnixFileMode.UserWrite |
                UnixFileMode.GroupRead | UnixFileMode.GroupWrite);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            ReleaseFileSafety.RejectLinksRecursive(Path);
            Directory.Delete(Path, recursive: true);
        }
    }
}
