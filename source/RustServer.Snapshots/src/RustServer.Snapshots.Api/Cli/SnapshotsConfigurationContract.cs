using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

public static class SnapshotsConfigurationContract
{
    private static string SchemaPath =>
        Path.Combine(AppContext.BaseDirectory, "configuration", "snapshots.schema.json");

    public static string GetSchemaJson()
    {
        return File.ReadAllText(SchemaPath);
    }

    public static SnapshotsConfigurationValidation ValidateFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Failure(2, "CONFIG_FILE", "file", "A configuration ENV path is required.");
        }

        string[] lines;

        try
        {
            lines = File.ReadAllLines(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            return Failure(2, "CONFIG_FILE", "file", "Cannot read the specified configuration ENV file.");
        }

        try
        {
            using var schema = JsonDocument.Parse(GetSchemaJson());
            return ValidateLines(lines, schema.RootElement);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return Failure(2, "CONFIG_SCHEMA", "schema", "The packaged Snapshots configuration schema is unavailable or invalid.");
        }
    }

    private static SnapshotsConfigurationValidation ValidateLines(
        IReadOnlyList<string> lines,
        JsonElement schema)
    {
        var errors = new List<SnapshotsConfigurationIssue>();
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var defaults = new List<SnapshotsConfigurationDefault>();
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
                errors.Add(new SnapshotsConfigurationIssue(
                    "CONFIG_SYNTAX", $"line:{index + 1}", "Expected KEY=VALUE."));
                continue;
            }

            var key = line[..separator];
            var value = line[(separator + 1)..].Trim();

            if (!Regex.IsMatch(key, @"\A[A-Z_][A-Z0-9_]*\z"))
            {
                errors.Add(new SnapshotsConfigurationIssue(
                    "CONFIG_SYNTAX", $"line:{index + 1}", "ENV keys must be uppercase identifiers."));
                continue;
            }

            if (!seen.Add(key))
            {
                errors.Add(new SnapshotsConfigurationIssue(
                    "CONFIG_DUPLICATE", key, "Duplicate configuration field."));
                continue;
            }

            var supported = properties.TryGetProperty(key, out var definition);
            var shared = sharedPatterns.Any(pattern => pattern.IsMatch(key));

            if (!supported && !shared)
            {
                errors.Add(new SnapshotsConfigurationIssue(
                    "CONFIG_UNKNOWN", key, "Unsupported field in the configuration ENV."));
                continue;
            }

            if (value.StartsWith('"') || value.StartsWith('\''))
            {
                errors.Add(new SnapshotsConfigurationIssue(
                    "CONFIG_SYNTAX", key, "ENV values must be unquoted."));
                continue;
            }

            if (!supported)
            {
                values.Add(key, value);
                continue;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add(new SnapshotsConfigurationIssue(
                    "CONFIG_INVALID", key, "Configuration field cannot be empty."));
                continue;
            }

            var configurationKey = definition.GetProperty("configurationKey").GetString()!;
            values.Add(configurationKey, value);
        }

        foreach (var field in schema.GetProperty("required").EnumerateArray())
        {
            var key = field.GetString()!;

            if (!seen.Contains(key))
            {
                errors.Add(new SnapshotsConfigurationIssue(
                    "CONFIG_REQUIRED", key, "Required Snapshots configuration field is missing."));
            }
        }

        if (errors.Count > 0)
        {
            return new SnapshotsConfigurationValidation(1, errors);
        }

        foreach (var property in properties.EnumerateObject())
        {
            if (seen.Contains(property.Name) ||
                !property.Value.TryGetProperty("default", out var defaultValue))
            {
                continue;
            }

            var value = defaultValue.ValueKind == JsonValueKind.String
                ? defaultValue.GetString()!
                : defaultValue.GetRawText();
            var configurationKey = property.Value.GetProperty("configurationKey").GetString()!;
            values.Add(configurationKey, value);
            defaults.Add(new SnapshotsConfigurationDefault(property.Name, value));
        }

        try
        {
            // Validation is read-only. Only packaged application defaults and the candidate file are used.
            var configuration = new ConfigurationBuilder()
                .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: true)
                .AddInMemoryCollection(values)
                .Build();

            var settings = SnapshotsApplicationConfiguration.Read(configuration);
            new SnapshotArchiveService(settings.SnapshotOptions, TimeProvider.System)
                .ValidateConfigurationReadOnly();

            return new SnapshotsConfigurationValidation(0, [], defaults, values);
        }
        catch (SnapshotConfigurationException exception)
        {
            return InvalidConfiguration(exception.Message, defaults);
        }
        catch (InvalidOperationException exception)
        {
            return InvalidConfiguration(exception.Message, defaults);
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException
            or OverflowException)
        {
            return Failure(1, "CONFIG_INVALID", "configuration", "An option has an invalid format or path.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Failure(2, "CONFIG_FILE", "configuration", "Unable to load application configuration defaults.");
        }
    }

    private static SnapshotsConfigurationValidation InvalidConfiguration(
        string message,
        IReadOnlyList<SnapshotsConfigurationDefault> defaults)
    {
        var match = Regex.Match(message, "'(?<field>[^']+)'");
        var field = match.Success ? match.Groups["field"].Value : "configuration";
        return new SnapshotsConfigurationValidation(
            1,
            [new SnapshotsConfigurationIssue("CONFIG_INVALID", field, message)],
            defaults);
    }

    private static SnapshotsConfigurationValidation Failure(
        int code,
        string kind,
        string field,
        string message)
    {
        return new SnapshotsConfigurationValidation(
            code,
            [new SnapshotsConfigurationIssue(kind, field, message)]);
    }
}
