using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using RustServer.Auth.Configuration;

namespace RustServer.Auth.Cli;

public sealed record ConfigurationIssue(string Code, string Field, string Message);

public sealed record ConfigurationDefault(string Field, string Value);

public sealed record ConfigurationValidation(
    int ExitCode,
    IReadOnlyList<ConfigurationIssue> Errors,
    IReadOnlyDictionary<string, string?>? Values = null,
    IReadOnlyList<ConfigurationDefault>? Defaults = null,
    IReadOnlyList<ConfigurationIssue>? Warnings = null);

/// <summary>
/// Parses application-owned ENV configuration using its published schema.
/// Both CLI validation and Launcher startup use this implementation.
/// </summary>
public static class AuthConfigurationContract
{
    private static string SchemaPath =>
        Path.Combine(AppContext.BaseDirectory, "configuration", "auth.schema.json");

    public static string GetSchemaJson()
    {
        return File.ReadAllText(SchemaPath);
    }

    public static ConfigurationValidation ValidateFile(string path)
    {
        return ReadFile(path, validateRuntime: true);
    }

    // Direct API development reads the same ENV syntax and supplied field
    // constraints. External environment variables may supply missing values.
    public static ConfigurationValidation ParseDevelopmentFile(string path)
    {
        return ReadFile(path, validateRuntime: false);
    }

    private static ConfigurationValidation ReadFile(string path, bool validateRuntime)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Failure(2, "CONFIG_FILE", "file", "A configuration file path is required.");
        }

        JsonDocument schema;

        try
        {
            schema = JsonDocument.Parse(GetSchemaJson());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or JsonException or InvalidOperationException)
        {
            return Failure(2, "CONFIG_SCHEMA", "schema", "The packaged Auth schema is unavailable.");
        }

        using (schema)
        {
            string[] lines;

            try
            {
                lines = File.ReadAllLines(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                or ArgumentException or NotSupportedException)
            {
                return Failure(2, "CONFIG_FILE", "file", "Cannot read the configuration file.");
            }

            try
            {
                return ValidateLines(path, lines, schema.RootElement, validateRuntime);
            }
            catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException
                or JsonException or ArgumentException)
            {
                return Failure(2, "CONFIG_SCHEMA", "schema", "The packaged Auth schema is invalid.");
            }
        }
    }

    private static ConfigurationValidation ValidateLines(
        string path,
        IReadOnlyList<string> lines,
        JsonElement schema,
        bool validateRuntime)
    {
        var errors = new List<ConfigurationIssue>();
        var warnings = new List<ConfigurationIssue>();
        var defaults = new List<ConfigurationDefault>();
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (validateRuntime)
        {
            ValidateFilePermissions(path, errors);
        }

        JsonElement properties = schema.GetProperty("properties");

        for (int index = 0; index < lines.Count; index++)
        {
            string line = lines[index].TrimStart();

            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
            {
                continue;
            }

            int separator = line.IndexOf('=');

            if (separator <= 0)
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_SYNTAX", $"line:{index + 1}", "Expected KEY=VALUE."));
                continue;
            }

            string key = line[..separator];

            if (!Regex.IsMatch(key, @"\A[A-Za-z_][A-Za-z0-9_]*\z"))
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_SYNTAX", $"line:{index + 1}", "Invalid environment field name."));
                continue;
            }

            if (!seen.Add(key))
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_DUPLICATE", key, "Duplicate configuration field."));
                continue;
            }

            if (!properties.TryGetProperty(key, out JsonElement definition))
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_UNKNOWN", key, "Unsupported configuration field."));
                continue;
            }

            string token = line[(separator + 1)..].Trim();

            if (!TryParseValue(token, out string value))
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_SYNTAX", key, "Invalid ENV quoting or escaping."));
                continue;
            }

            string? type = definition.GetProperty("type").GetString();

            if (type == "boolean" && !bool.TryParse(value, out _))
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_TYPE", key, "Expected true or false."));
                continue;
            }

            if (type == "string" &&
                definition.TryGetProperty("minLength", out JsonElement length) &&
                value.Length < length.GetInt32())
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_INVALID", key, $"Value must be at least {length.GetInt32()} characters."));
                continue;
            }

            if (type is not ("string" or "boolean"))
            {
                throw new InvalidOperationException("Unsupported schema field type.");
            }

            if (definition.TryGetProperty("deprecated", out JsonElement deprecated) &&
                deprecated.GetBoolean())
            {
                warnings.Add(new ConfigurationIssue(
                    "CONFIG_DEPRECATED", key, "Legacy configuration field; remove when possible."));
            }

            if (definition.TryGetProperty("ignored", out JsonElement ignored) &&
                ignored.GetBoolean())
            {
                continue;
            }

            values[key.Replace("__", ":", StringComparison.Ordinal)] = value;
        }

        if (validateRuntime)
        {
            foreach (JsonElement required in schema.GetProperty("required").EnumerateArray())
            {
                string key = required.GetString()!;

                if (!seen.Contains(key))
                {
                    errors.Add(new ConfigurationIssue(
                        "CONFIG_REQUIRED", key, "Required configuration field is missing."));
                }
            }

            ValidateDependencies(schema, seen, errors);
            ValidateExternalRuntimeSettings(schema, errors);
        }

        foreach (JsonProperty property in properties.EnumerateObject())
        {
            if (seen.Contains(property.Name) ||
                !property.Value.TryGetProperty("default", out JsonElement defaultValue))
            {
                continue;
            }

            string value = defaultValue.ValueKind == JsonValueKind.String
                ? defaultValue.GetString()!
                : defaultValue.ToString();

            defaults.Add(new ConfigurationDefault(property.Name, value));
            values[property.Name.Replace("__", ":", StringComparison.Ordinal)] = value;
        }

        if (errors.Count > 0)
        {
            return new ConfigurationValidation(1, errors, null, defaults, warnings);
        }

        return new ConfigurationValidation(0, errors, values, defaults, warnings);
    }

    private static void ValidateDependencies(
        JsonElement schema,
        HashSet<string> seen,
        List<ConfigurationIssue> errors)
    {
        if (!schema.TryGetProperty("dependentRequired", out JsonElement dependencies))
        {
            return;
        }

        foreach (JsonProperty dependency in dependencies.EnumerateObject())
        {
            if (!seen.Contains(dependency.Name))
            {
                continue;
            }

            foreach (JsonElement required in dependency.Value.EnumerateArray())
            {
                string requiredKey = required.GetString()!;

                if (!seen.Contains(requiredKey))
                {
                    errors.Add(new ConfigurationIssue(
                        "CONFIG_REQUIRED", requiredKey,
                        $"Field is required when {dependency.Name} is configured."));
                }
            }
        }
    }

    private static void ValidateExternalRuntimeSettings(
        JsonElement schema,
        List<ConfigurationIssue> errors)
    {
        if (!schema.TryGetProperty("externalRuntimeConfiguration", out JsonElement external))
        {
            return;
        }

        foreach (JsonProperty setting in external.EnumerateObject())
        {
            bool required = setting.Value.GetProperty("required").GetBoolean();
            string? value = Environment.GetEnvironmentVariable(setting.Name);

            if (string.IsNullOrWhiteSpace(value))
            {
                if (required)
                {
                    errors.Add(new ConfigurationIssue(
                        "CONFIG_REQUIRED", setting.Name,
                        "Required external runtime setting is unavailable."));
                }

                continue;
            }

            if (setting.Name != "RUSTSERVER_AUTH_URL")
            {
                throw new InvalidOperationException("Unsupported external runtime setting.");
            }

            try
            {
                AuthTopology.RequireUrl(value);
            }
            catch (InvalidOperationException)
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_INVALID", setting.Name,
                    "Expected an HTTP loopback URL with an explicit port."));
            }
        }
    }

    private static void ValidateFilePermissions(
        string path,
        List<ConfigurationIssue> errors)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_PERMISSIONS", "file", "Configuration file must not be a symbolic link."));
                return;
            }

            UnixFileMode mode = File.GetUnixFileMode(path);
            UnixFileMode forbidden = UnixFileMode.OtherRead | UnixFileMode.OtherWrite |
                UnixFileMode.OtherExecute | UnixFileMode.GroupWrite;

            if ((mode & forbidden) != 0)
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_PERMISSIONS", "file",
                    "Configuration must not be group-writable or accessible to other users."));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            errors.Add(new ConfigurationIssue(
                "CONFIG_PERMISSIONS", "file", "Cannot inspect configuration permissions."));
        }
    }

    private static bool TryParseValue(string token, out string value)
    {
        value = token;

        if (token.Length == 0)
        {
            return true;
        }

        const char doubleQuote = '"';
        const char singleQuote = (char)39;
        const char backslash = (char)92;
        const char backtick = (char)96;

        if (token[0] != doubleQuote && token[0] != singleQuote)
        {
            // Bootstrap quotes values containing special characters.
            // Unquoted values may contain spaces (for example SQLite connection strings).
            return !token.Contains(doubleQuote) &&
                !token.Contains(singleQuote) &&
                !token.Contains(backslash);
        }

        char quote = token[0];

        if (token.Length < 2 || token[^1] != quote)
        {
            return false;
        }

        string inner = token[1..^1];

        if (quote == singleQuote)
        {
            value = inner;
            return !inner.Contains(singleQuote);
        }

        var result = new StringBuilder();

        for (int index = 0; index < inner.Length; index++)
        {
            char current = inner[index];

            if (current == doubleQuote)
            {
                return false;
            }

            if (current != backslash)
            {
                result.Append(current);
                continue;
            }

            if (++index >= inner.Length)
            {
                return false;
            }

            char next = inner[index];

            if (next is not (backslash or doubleQuote or '$' or backtick))
            {
                return false;
            }

            result.Append(next);
        }

        value = result.ToString();
        return true;
    }

    private static ConfigurationValidation Failure(
        int exitCode,
        string code,
        string field,
        string message)
    {
        return new ConfigurationValidation(
            exitCode,
            [new ConfigurationIssue(code, field, message)]);
    }
}
