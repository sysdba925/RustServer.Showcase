using System.Text.Json;
using System.Text.Json.Serialization;

namespace RustServer.Control.Infrastructure.ReleaseApply;

public enum ProtectedPathAction
{
    DenyRust,
    MergePreserveExisting,
    ReplaceFromRust
}

/// <summary>
/// Strict, file-backed path policy shared by both Rust application workflows and
/// installation verification. Paths are Runtime-relative directory prefixes.
/// server/ and oxide/ are protected independently of the file's contents.
/// </summary>
public sealed class ProtectedPathRules
{
    private const string ConfigurationKey = "RUSTSERVER_RELEASE_APPLY_PROTECTED_PATHS_FILE";
    private readonly IReadOnlyList<Rule> _rules;

    private sealed record Rule(string Path, ProtectedPathAction Action);

    private sealed class Document
    {
        [JsonPropertyName("version")]
        public required int Version { get; init; }

        [JsonPropertyName("rules")]
        public required RuleEntry[] Rules { get; init; }
    }

    private sealed class RuleEntry
    {
        [JsonPropertyName("path")]
        public required string Path { get; init; }

        [JsonPropertyName("action")]
        public required string Action { get; init; }
    }

    private ProtectedPathRules(IReadOnlyList<Rule> rules) => _rules = rules;

    public static ProtectedPathRules Load(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            throw new InvalidDataException(
                $"'{ConfigurationKey}' must reference an existing absolute protected-paths.json file.");
        }

        var full = Path.GetFullPath(path);
        if (!File.Exists(full))
        {
            throw new InvalidDataException($"Protected Paths configuration is missing: '{full}'.");
        }

        // A root-managed config file must not be redirected through a symlink,
        // including an ancestor directory.
        for (var current = full; current is not null; current = Path.GetDirectoryName(current))
        {
            ReleaseFileSafety.RejectLink(current);
            if (Path.GetPathRoot(current) == current)
            {
                break;
            }
        }

        Document document;
        try
        {
            document = JsonSerializer.Deserialize<Document>(File.ReadAllText(full),
                new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = false,
                    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
                }) ?? throw new InvalidDataException("Protected Paths JSON is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Protected Paths JSON is invalid: {exception.Message}", exception);
        }

        if (document.Version != 1 || document.Rules is null || document.Rules.Length == 0)
        {
            throw new InvalidDataException("Protected Paths requires version 1 and a nonempty rules array.");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rules = new List<Rule>(document.Rules.Length);
        foreach (var entry in document.Rules)
        {
            if (entry is null || !IsSafeDirectoryPrefix(entry.Path))
            {
                throw new InvalidDataException($"Protected Paths has an unsafe Runtime-relative directory path.");
            }

            var action = entry.Action switch
            {
                "deny-rust" => ProtectedPathAction.DenyRust,
                "merge-preserve-existing" => ProtectedPathAction.MergePreserveExisting,
                "replace-from-rust" => ProtectedPathAction.ReplaceFromRust,
                _ => throw new InvalidDataException(
                    $"Unsupported Protected Paths action '{entry.Action}' for '{entry.Path}'.")
            };

            if (!seen.Add(entry.Path))
            {
                throw new InvalidDataException($"Duplicate Protected Paths rule for '{entry.Path}'.");
            }

            if ((IsInside(entry.Path, "server/") || IsInside(entry.Path, "oxide/")) &&
                action != ProtectedPathAction.DenyRust)
            {
                throw new InvalidDataException(
                    $"Protected Paths cannot override mandatory Rust-denied directory '{entry.Path}'.");
            }

            rules.Add(new Rule(entry.Path, action));
        }

        return new ProtectedPathRules(rules.OrderByDescending(rule => rule.Path.Length).ToArray());
    }

    public ProtectedPathAction Resolve(string relativePath)
    {
        var normalized = relativePath.Replace(Path.DirectorySeparatorChar, '/')
            .Replace(Path.AltDirectorySeparatorChar, '/').TrimEnd('/') + "/";

        if (IsInside(normalized, "server/") || IsInside(normalized, "oxide/"))
        {
            return ProtectedPathAction.DenyRust;
        }

        foreach (var rule in _rules)
        {
            if (IsInside(normalized, rule.Path))
            {
                return rule.Action;
            }
        }

        return ProtectedPathAction.ReplaceFromRust;
    }

    /// <summary>Whether a descendant can have a preservation rule even when its parent is replaced.</summary>
    public bool HasPreservedDescendant(string relativeDirectory) =>
        _rules.Any(rule => rule.Action == ProtectedPathAction.MergePreserveExisting &&
            IsInside(rule.Path, relativeDirectory.TrimEnd('/') + "/"));

    private static bool IsInside(string child, string parent) =>
        child.StartsWith(parent, StringComparison.OrdinalIgnoreCase);

    private static bool IsSafeDirectoryPrefix(string? path)
    {
        if (string.IsNullOrEmpty(path) || !path.EndsWith("/", StringComparison.Ordinal) ||
            path.StartsWith("/", StringComparison.Ordinal) || path.Contains('\\') ||
            path.Contains(':') || path.Contains('\0') ||
            path.Split('/')[..^1].Any(segment =>
                segment.Length == 0 || segment is "." or ".." ||
                segment.Any(character => char.IsControl(character))))
        {
            return false;
        }

        return true;
    }
}
