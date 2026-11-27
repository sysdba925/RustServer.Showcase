using RustServer.Control.Application.Permissions;
using RustServer.Control.Infrastructure.Servers;
using System.Text;
using System.Text.RegularExpressions;

namespace RustServer.Control.Infrastructure.Permissions;

/// <summary>
/// Owns Rust's server/{identity}/cfg/users.cfg. Never rewrites the live file.
/// </summary>
public sealed class RustUsersConfigPermissionsStore(RustServerControlOptions _options) : IRustPermissionsStore
{
    private static readonly Regex PrivilegedLine = new(
        @"^\s*(?<command>ownerid|moderatorid)(?:\s+|$)(?<arguments>.*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public async Task<RustPermissionsSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var path = ResolveSafePath();
            var content = File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken) : null;
            return Parse(content);
        }
        catch (PermissionsException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new PermissionsException("permissionsFileUnavailable", 500,
                "Rust permissions file could not be read safely.", exception);
        }
    }

    public async Task WriteAsync(RustPermissionsSnapshot expected,
        IReadOnlyDictionary<string, string> desired,
        CancellationToken cancellationToken)
    {
        var temporary = string.Empty;
        try
        {
            var path = ResolveSafePath();
            var directory = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(directory);
            path = ResolveSafePath(); // Verify new directories are not symlinks.
            var currentContent = File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken) : null;
            if (!string.Equals(currentContent, expected.OriginalContent, StringComparison.Ordinal))
            {
                throw new PermissionsException("permissionsPreviewStale", 409,
                    "Rust permissions file changed during apply.");
            }

            var newline = expected.OriginalContent?.Contains("\r\n", StringComparison.Ordinal) == true ? "\r\n" : "\n";
            var lines = expected.UnmanagedLines.ToList();
            foreach (var entry in desired.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (!PermissionsPreviewBuilder.ValidSteamId(entry.Key) ||
                    entry.Value is not ("owner" or "moderator"))
                {
                    throw new PermissionsException("invalidRustConfig", 409, "Cannot write invalid permissions.");
                }

                lines.Add((entry.Value == "owner" ? "ownerid " : "moderatorid ") +
                    entry.Key + " \"Control\" \"Auth synced\"");
            }

            var content = string.Join(newline, lines);
            if (content.Length > 0 && !content.EndsWith(newline, StringComparison.Ordinal))
            {
                content += newline;
            }

            temporary = Path.Combine(directory, ".users.cfg." + Guid.NewGuid().ToString("N") + ".tmp");
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 8192, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                if (OperatingSystem.IsLinux())
                {
                    File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }

                var buffer = new UTF8Encoding(false).GetBytes(content);
                await stream.WriteAsync(buffer, cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            if (OperatingSystem.IsLinux() && File.Exists(path))
            {
                var oldMode = File.GetUnixFileMode(path);
                File.SetUnixFileMode(temporary, oldMode);
            }

            // Recheck after writing temp so late symlink substitution fails closed.
            path = ResolveSafePath();
            currentContent = File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken) : null;
            if (!string.Equals(currentContent, expected.OriginalContent, StringComparison.Ordinal))
            {
                throw new PermissionsException("permissionsPreviewStale", 409,
                    "Rust permissions file changed during apply.");
            }

            File.Move(temporary, path, overwrite: true);
        }
        catch (PermissionsException) { throw; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new PermissionsException("permissionsFileUnavailable", 500,
                "Rust permissions could not be saved safely.", exception);
        }
        finally
        {
            if (temporary.Length > 0)
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (IOException) { /* best-effort temp cleanup */ }
                catch (UnauthorizedAccessException) { /* best-effort temp cleanup */ }
            }
        }
    }

    public static RustPermissionsSnapshot Parse(string? content)
    {
        var roles = new Dictionary<string, string>(StringComparer.Ordinal);
        var unrelated = new List<string>();
        var errors = new List<string>();
        if (content is null)
        {
            return new RustPermissionsSnapshot(roles, unrelated, null, errors);
        }

        using var reader = new StringReader(content);
        string? line;
        var lineNumber = 0;
        while ((line = reader.ReadLine()) is not null)
        {
            lineNumber++;
            var match = PrivilegedLine.Match(line);
            if (!match.Success)
            {
                unrelated.Add(line);
                continue;
            }

            if (!TryTokenize(match.Groups["arguments"].Value, out var tokens) ||
                tokens.Count is < 1 or > 3 || !PermissionsPreviewBuilder.ValidSteamId(tokens[0]))
            {
                errors.Add("Invalid privileged users.cfg directive at line " + lineNumber + ".");
                continue;
            }
            var role = match.Groups["command"].Value.Equals("ownerid", StringComparison.OrdinalIgnoreCase)
                ? "owner" : "moderator";
            if (!roles.TryAdd(tokens[0], role))
            {
                errors.Add("Duplicate privileged SteamID64 in users.cfg at line " + lineNumber + ".");
            }
        }

        return new RustPermissionsSnapshot(roles, unrelated, content, errors);
    }

    private static bool TryTokenize(string text, out List<string> tokens)
    {
        tokens = [];
        var index = 0;
        while (index < text.Length)
        {
            while (index < text.Length && char.IsWhiteSpace(text[index]))
            {
                index++;
            }

            if (index >= text.Length || text.AsSpan(index).StartsWith("//", StringComparison.Ordinal) ||
                text[index] == '#')
            {
                break;
            }

            var token = new StringBuilder();
            if (text[index] == '"')
            {
                index++;
                var closed = false;
                while (index < text.Length)
                {
                    var c = text[index++];
                    if (c == '"')
                    {
                        closed = true; break;
                    }
                    if (c == '\\' && index < text.Length && text[index] == '"')
                    {
                        c = text[index++];
                    }

                    token.Append(c);
                }
                if (!closed || (index < text.Length && !char.IsWhiteSpace(text[index])))
                {
                    return false;
                }
            }
            else
            {
                while (index < text.Length && !char.IsWhiteSpace(text[index]))
                {
                    token.Append(text[index++]);
                }
            }

            if (token.Length == 0)
            {
                return false;
            }

            tokens.Add(token.ToString());
        }

        return true;
    }

    private string ResolveSafePath()
    {
        var root = _options.RustServerDataPath;
        var identity = _options.RustServerIdentity;
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root) ||
            string.IsNullOrEmpty(identity) || identity.Length > 64 ||
            identity is "." or ".." ||
            identity.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')))
        {
            throw new PermissionsException("permissionsFileNotConfigured", 503,
                "Rust data directory or server identity is not configured correctly.");
        }

        var fullRoot = Path.GetFullPath(root);
        var path = Path.GetFullPath(Path.Combine(fullRoot, "server", identity, "cfg", "users.cfg"));
        if (!path.StartsWith(fullRoot.TrimEnd(Path.DirectorySeparatorChar) +
            Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new PermissionsException("permissionsFileNotConfigured", 503,
                "Rust users.cfg path escapes the configured data directory.");
        }

        // Deny symlinks at every existing ancestor, not just users.cfg itself.
        for (var directory = new DirectoryInfo(Path.GetDirectoryName(path)!);
             directory is not null; directory = directory.Parent)
        {
            if (directory.LinkTarget is not null)
            {
                throw new PermissionsException("permissionsFileUnsafe", 409,
                    "Rust permissions directory contains a symbolic link.");
            }
        }

        if (new FileInfo(path).LinkTarget is not null)
        {
            throw new PermissionsException("permissionsFileUnsafe", 409,
                "Rust users.cfg must not be a symbolic link.");
        }

        return path;
    }
}
