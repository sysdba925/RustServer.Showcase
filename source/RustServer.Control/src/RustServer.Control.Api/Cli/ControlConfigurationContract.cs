using System.Text.Json;
using System.Text.RegularExpressions;

namespace RustServer.Control.Api.Cli;

/// <summary>
/// Reads Control's settings from the shared platform topology ENV file.
/// The API retains its existing runtime-specific validation.
/// </summary>
public static class ControlConfigurationContract
{
    private static string SchemaPath =>
        Path.Combine(AppContext.BaseDirectory, "configuration", "control.schema.json");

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

        string[] lines;

        try
        {
            lines = File.ReadAllLines(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            return Failure(2, "CONFIG_FILE", "file", "Cannot read the specified ENV file.");
        }

        try
        {
            using var schema = JsonDocument.Parse(GetSchemaJson());
            return ValidateLines(lines, schema.RootElement);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return Failure(2, "CONFIG_SCHEMA", "schema", "The packaged Control schema is unavailable or invalid.");
        }
    }

    private static ConfigurationValidation ValidateLines(IReadOnlyList<string> lines, JsonElement schema)
    {
        var errors = new List<ConfigurationIssue>();
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var properties = schema.GetProperty("properties");
        var sharedTopologyPatterns = schema.GetProperty("patternProperties")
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
                    "CONFIG_SYNTAX", $"line:{index + 1}", "Expected KEY=VALUE."));
                continue;
            }

            var key = line[..separator];
            var value = line[(separator + 1)..].Trim();

            if (!Regex.IsMatch(key, @"\A[A-Za-z_][A-Za-z0-9_]*\z"))
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_SYNTAX", $"line:{index + 1}", "Invalid ENV field name."));
                continue;
            }

            if (!seen.Add(key))
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_DUPLICATE", key, "Duplicate topology field."));
                continue;
            }

            var isControlField = properties.TryGetProperty(key, out _);
            var isSharedTopologyField = sharedTopologyPatterns.Any(pattern => pattern.IsMatch(key));

            if (!isControlField && !isSharedTopologyField)
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_UNKNOWN", key, "Unsupported field in shared topology ENV."));
                continue;
            }

            // The platform-owned topology.env is a set of unquoted KEY=VALUE entries.
            if (value.StartsWith('"') || value.StartsWith((char)39))
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_SYNTAX", key, "Topology values must be unquoted."));
                continue;
            }

            if (!isControlField)
            {
                // Another service owns this field in the same platform topology file.
                continue;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add(new ConfigurationIssue(
                    "CONFIG_INVALID", key, "Required topology value is empty."));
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
                    "CONFIG_REQUIRED", key, "Required Control topology field is missing."));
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
