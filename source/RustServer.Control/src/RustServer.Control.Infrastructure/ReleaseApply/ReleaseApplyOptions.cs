namespace RustServer.Control.Infrastructure.ReleaseApply;

/// <summary>
/// Environment-only Release Apply configuration. The service never guesses runtime paths
/// or loads this feature's settings from appsettings.json.
/// </summary>
public sealed class ReleaseApplyOptions
{
    private const string EnvironmentPrefix = "RUSTSERVER_RELEASE_APPLY_";

    public string Provider { get; init; } = "GitHub";
    public string Repository { get; init; } = string.Empty;
    public string TokenFile { get; init; } = string.Empty;
    public string ProtectedPathsFile { get; init; } = string.Empty;
    public string RuntimeRoot { get; init; } = string.Empty;
    public string CacheRoot { get; init; } = string.Empty;
    public string WorkspaceRoot { get; init; } = string.Empty;
    public string StateRoot { get; init; } = string.Empty;
    public string ManifestAsset { get; init; } = "manifest.json";
    public string RustAsset { get; init; } = "rust.zip";
    public string OxideAsset { get; init; } = "oxide.zip";
    public int FormatVersion { get; init; } = 1;

    public static ReleaseApplyOptions FromEnvironment(Func<string, string?>? read = null)
    {
        read ??= Environment.GetEnvironmentVariable;

        string ReadValue(string key)
        {
            var value = read(EnvironmentPrefix + key);
            return value?.Trim() ?? string.Empty;
        }

        string ReadOrDefault(string key, string defaultValue)
        {
            var value = ReadValue(key);

            if (string.IsNullOrEmpty(value))
            {
                return defaultValue;
            }

            return value;
        }

        var formatVersionValue = ReadOrDefault("FORMAT_VERSION", "1");

        if (!int.TryParse(formatVersionValue, out var formatVersion) || formatVersion < 1)
        {
            throw new ArgumentException(
                $"Environment variable '{EnvironmentPrefix}FORMAT_VERSION' must be a positive integer; received '{formatVersionValue}'.",
                nameof(formatVersionValue));
        }

        return new ReleaseApplyOptions
        {
            Provider = ReadOrDefault("PROVIDER", "GitHub"),
            Repository = ReadValue("REPOSITORY"),
            TokenFile = ReadValue("TOKEN_FILE"),
            ProtectedPathsFile = ReadValue("PROTECTED_PATHS_FILE"),
            RuntimeRoot = ReadValue("RUNTIME_ROOT"),
            CacheRoot = ReadValue("CACHE_ROOT"),
            WorkspaceRoot = ReadValue("WORKSPACE_ROOT"),
            StateRoot = ReadValue("STATE_ROOT"),
            ManifestAsset = ReadOrDefault("MANIFEST_ASSET", "manifest.json"),
            RustAsset = ReadOrDefault("RUST_ASSET", "rust.zip"),
            OxideAsset = ReadOrDefault("OXIDE_ASSET", "oxide.zip"),
            FormatVersion = formatVersion
        };
    }

    public void Validate()
    {
        ValidateProvider();
        ValidateRepository();
        ValidateDirectories();
        ValidateAssets();
        if (string.IsNullOrWhiteSpace(ProtectedPathsFile) || !Path.IsPathFullyQualified(ProtectedPathsFile))
        {
            throw new ArgumentException(
                $"Environment variable '{EnvironmentPrefix}PROTECTED_PATHS_FILE' must specify an absolute protected-paths.json file.",
                nameof(ProtectedPathsFile));
        }

        if (TokenFile.Length > 0 && !Path.IsPathFullyQualified(TokenFile))
        {
            throw new ArgumentException(
                $"Environment variable '{EnvironmentPrefix}TOKEN_FILE' must contain an absolute path; received '{TokenFile}'.",
                nameof(TokenFile));
        }
    }

    private void ValidateProvider()
    {
        if (!string.Equals(Provider, "GitHub", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                $"Unsupported Release Apply provider '{Provider}'. Only GitHub is supported.",
                nameof(Provider));
        }
    }

    private void ValidateRepository()
    {
        var parts = Repository.Split('/');

        if (parts.Length != 2 || parts.Any(IsInvalidRepositoryPart))
        {
            throw new ArgumentException(
                $"Release repository '{Repository}' is invalid. Supply '{EnvironmentPrefix}REPOSITORY' as owner/repository.",
                nameof(Repository));
        }
    }

    private static bool IsInvalidRepositoryPart(string part)
    {
        if (string.IsNullOrWhiteSpace(part) || part is "." or "..")
        {
            return true;
        }

        return part.Any(character =>
            !char.IsLetterOrDigit(character) && character is not ('-' or '_' or '.'));
    }

    private void ValidateDirectories()
    {
        var configuredRoots = new (string Name, string Value)[]
        {
            (nameof(RuntimeRoot), RuntimeRoot),
            (nameof(CacheRoot), CacheRoot),
            (nameof(WorkspaceRoot), WorkspaceRoot),
            (nameof(StateRoot), StateRoot)
        };

        var normalizedRoots = new List<(string Name, string Path)>();

        foreach (var configured in configuredRoots)
        {
            var normalized = ValidateDirectory(configured.Name, configured.Value);
            normalizedRoots.Add((configured.Name, normalized));
        }

        for (var i = 0; i < normalizedRoots.Count; i++)
        {
            for (var j = i + 1; j < normalizedRoots.Count; j++)
            {
                var first = normalizedRoots[i];
                var second = normalizedRoots[j];
                var firstContainsSecond = second.Path.StartsWith(first.Path, StringComparison.Ordinal);
                var secondContainsFirst = first.Path.StartsWith(second.Path, StringComparison.Ordinal);

                if (firstContainsSecond || secondContainsFirst)
                {
                    throw new ArgumentException(
                        $"Release Apply paths '{first.Name}' and '{second.Name}' overlap: '{first.Path}' and '{second.Path}'.");
                }
            }
        }
    }

    private static string ValidateDirectory(string name, string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value))
        {
            throw new ArgumentException(
                $"Release Apply path '{name}' must be an explicitly supplied absolute directory; received '{value}'.",
                name);
        }

        var full = Path.GetFullPath(value);
        var root = Path.GetPathRoot(full);

        if (string.Equals(full, root, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"Filesystem root '{full}' is not a safe value for '{name}'.",
                name);
        }

        return Path.TrimEndingDirectorySeparator(full) + Path.DirectorySeparatorChar;
    }

    private void ValidateAssets()
    {
        ValidateAssetName(ManifestAsset, nameof(ManifestAsset));
        ValidateAssetName(RustAsset, nameof(RustAsset));
        ValidateAssetName(OxideAsset, nameof(OxideAsset));

        var names = new[] { ManifestAsset, RustAsset, OxideAsset };
        var distinctCount = names.Distinct(StringComparer.OrdinalIgnoreCase).Count();

        if (distinctCount != names.Length)
        {
            throw new ArgumentException(
                $"Release assets '{ManifestAsset}', '{RustAsset}' and '{OxideAsset}' must have distinct filenames.");
        }
    }

    private static void ValidateAssetName(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            value is "." or ".." ||
            value != Path.GetFileName(value) ||
            value.Contains('/') ||
            value.Contains((char)92))
        {
            throw new ArgumentException(
                $"Release Apply asset '{name}' must be a plain filename; received '{value}'.",
                name);
        }
    }
}
