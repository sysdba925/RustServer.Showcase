using System.Text.Json;
using System.Text.RegularExpressions;

namespace RustServer.Versions.Api.Cli;

/// <summary>
/// Reads the shared platform topology and Rust Dedicated ENV files.
/// Runtime-specific URL and bind-host validation remains in the API.
/// </summary>
public static class VersionsConfigurationContract
{
    private static string SchemaPath =>
        Path.Combine(AppContext.BaseDirectory, "configuration", "versions.schema.json");

    public static string GetSchemaJson()
    {
        return File.ReadAllText(SchemaPath);
    }

    public static ConfigurationValidation ValidateFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Failure(2, "CONFIG_FILE", "file", "An ENV file path is required.");
        }

        try
        {
            using var schema = JsonDocument.Parse(GetSchemaJson());
            var topology = ReadAndValidate(path, schema.RootElement, "topology");

            if (topology.FailureCode != 0)
            {
                return topology;
            }

            var rustServerSchema = schema.RootElement.GetProperty("rustServerEnv");
            var rustServerFileName = rustServerSchema.GetProperty("fileName").GetString();
            if (string.IsNullOrWhiteSpace(rustServerFileName)
                || Path.GetFileName(rustServerFileName) != rustServerFileName)
            {
                throw new InvalidOperationException("The Rust server ENV file name is invalid.");
            }

            var configurationDirectory = Path.GetDirectoryName(Path.GetFullPath(path))!;
            var rustServerPath = Path.Combine(configurationDirectory, rustServerFileName);
            var rustServer = ReadAndValidate(rustServerPath, rustServerSchema, "rust-server");

            if (rustServer.FailureCode != 0)
            {
                return rustServer;
            }

            var values = topology.Configuration!.ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
            var installationPath = rustServer.Configuration!["RUST_SERVER_PATH"]!;

            values["RustVersions:AppManifestPath"] = Path.Combine(
                installationPath, "steamapps", "appmanifest_258550.acf");
            values["OxideVersions:AssemblyPath"] = Path.Combine(
                installationPath, "RustDedicated_Data", "Managed", "Oxide.Rust.dll");

            return new ConfigurationValidation(0, [], values);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return Failure(2, "CONFIG_SCHEMA", "schema", "The packaged Versions schema is unavailable or invalid.");
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return Failure(2, "CONFIG_FILE", "file", "The specified ENV file path is invalid.");
        }
    }

    private static ConfigurationValidation ReadAndValidate(
        string path,
        JsonElement schema,
        string fileLabel)
    {
        string[] lines;

        try
        {
            lines = File.ReadAllLines(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            return Failure(2, "CONFIG_FILE", "file", $"Cannot read the {fileLabel} ENV file.");
        }

        return ValidateLines(lines, schema, fileLabel);
    }

    private static ConfigurationValidation ValidateLines(
        IReadOnlyList<string> lines,
        JsonElement schema,
        string fileLabel)
    {
        var errors = new List<ConfigurationIssue>();
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var properties = schema.GetProperty("properties");
        var sharedPatterns = schema.GetProperty("patternProperties")
            .EnumerateObject()
            .Select(property => new Regex(property.Name, RegexOptions.CultureInvariant))
            .ToArray();

        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index].Trim();

            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var separator = line.IndexOf('=');

            if (separator <= 0)
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_SYNTAX", $"{fileLabel}:line:{index + 1}", "Expected KEY=VALUE."));
                continue;
            }

            var key = line[..separator];
            var value = line[(separator + 1)..].Trim();

            if (!Regex.IsMatch(key, @"\A[A-Z_][A-Z0-9_]*\z"))
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_SYNTAX", $"{fileLabel}:line:{index + 1}", "Invalid ENV field name."));
                continue;
            }

            if (!seen.Add(key))
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_DUPLICATE", key, $"Duplicate field in {fileLabel} ENV."));
                continue;
            }

            var isVersionsField = properties.TryGetProperty(key, out var fieldSchema);
            var isSharedField = sharedPatterns.Any(pattern => pattern.IsMatch(key));

            if (!isVersionsField && !isSharedField)
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_UNKNOWN", key, $"Unsupported field in {fileLabel} ENV."));
                continue;
            }

            if (value.StartsWith('"') || value.StartsWith((char)39))
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_SYNTAX", key, "ENV values must be unquoted."));
                continue;
            }

            if (!isVersionsField)
            {
                // Other platform components own these settings.
                continue;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_INVALID", key, "Required ENV value is empty."));
                continue;
            }

            if (fieldSchema.TryGetProperty("pattern", out var requiredPattern)
                && !Regex.IsMatch(value, requiredPattern.GetString()!, RegexOptions.CultureInvariant))
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_INVALID", key, "The value does not satisfy the schema constraint."));
                continue;
            }

            values.Add(key, value);
        }

        foreach (var field in schema.GetProperty("required").EnumerateArray())
        {
            var key = field.GetString()!;

            if (!seen.Contains(key))
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_REQUIRED", key, $"Required Versions field is missing from {fileLabel} ENV."));
            }
        }

        return errors.Count > 0
            ? new ConfigurationValidation(1, errors)
            : new ConfigurationValidation(0, [], values);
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
