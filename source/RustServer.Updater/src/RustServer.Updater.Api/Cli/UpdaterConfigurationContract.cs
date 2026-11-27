using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace RustServer.Updater.Api.Cli;

public static class UpdaterConfigurationContract
{
    private static string SchemaPath =>
        Path.Combine(AppContext.BaseDirectory, "configuration", "updater.schema.json");

    public static string ReadSchema()
    {
        return File.ReadAllText(SchemaPath);
    }

    public static UpdaterConfigurationValidation ValidateFile(string path)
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
            using var schema = JsonDocument.Parse(ReadSchema());
            return ValidateLines(lines, schema.RootElement);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or JsonException or KeyNotFoundException)
        {
            return Failure(2, "CONFIG_SCHEMA", "schema", "The packaged Updater configuration schema is unavailable or invalid.");
        }
    }

    private static UpdaterConfigurationValidation ValidateLines(
        IReadOnlyList<string> lines,
        JsonElement schema)
    {
        var errors = new List<UpdaterConfigurationIssue>();
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var defaults = new List<UpdaterConfigurationDefault>();
        var properties = schema.GetProperty("properties");
        var allowedPlatformPatterns = schema.GetProperty("patternProperties")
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
                errors.Add(new UpdaterConfigurationIssue(
                    "CONFIG_SYNTAX", $"line:{index + 1}", "Expected KEY=VALUE."));
                continue;
            }

            var key = line[..separator];
            var value = line[(separator + 1)..].Trim();

            if (!Regex.IsMatch(key, @"\A[A-Z_][A-Z0-9_]*\z"))
            {
                errors.Add(new UpdaterConfigurationIssue(
                    "CONFIG_SYNTAX", $"line:{index + 1}", "ENV keys must be uppercase identifiers."));
                continue;
            }

            if (!seen.Add(key))
            {
                errors.Add(new UpdaterConfigurationIssue(
                    "CONFIG_DUPLICATE", key, "Duplicate configuration field."));
                continue;
            }

            var known = properties.TryGetProperty(key, out var field);
            var shared = allowedPlatformPatterns.Any(pattern => pattern.IsMatch(key));

            if (!known && !shared)
            {
                errors.Add(new UpdaterConfigurationIssue(
                    "CONFIG_UNKNOWN", key, "Unsupported configuration field."));
                continue;
            }

            if (value.StartsWith('"') || value.StartsWith('\''))
            {
                errors.Add(new UpdaterConfigurationIssue(
                    "CONFIG_SYNTAX", key, "ENV values must be unquoted."));
                continue;
            }

            if (!known)
            {
                // Other topology keys are accepted but not forwarded into the Updater host.
                continue;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add(new UpdaterConfigurationIssue(
                    "CONFIG_INVALID", key, "Configuration field cannot be empty."));
                continue;
            }

            var type = field.GetProperty("type").GetString();

            if (type == "integer" &&
                (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var numeric)
                || (key != "RUSTSERVER_UPDATER_PORT" && numeric <= 0)
                || (key == "PACKAGEPREPARATION__MAXIMUMARCHIVEENTRIES" && numeric > int.MaxValue)))
            {
                errors.Add(new UpdaterConfigurationIssue(
                    "CONFIG_INVALID", key, "Expected a positive integer."));
                continue;
            }

            if (type == "string" && field.GetProperty("constraints").GetString()!
                    .StartsWith("Absolute", StringComparison.Ordinal) &&
                !value.StartsWith("/", StringComparison.Ordinal) &&
                !Path.IsPathFullyQualified(value))
            {
                errors.Add(new UpdaterConfigurationIssue(
                    "CONFIG_INVALID", key, "Expected an absolute filesystem path."));
                continue;
            }

            var configKey = field.GetProperty("configurationKey").GetString()!;
            values.Add(configKey, value);
        }

        foreach (var field in schema.GetProperty("required").EnumerateArray())
        {
            var key = field.GetString()!;

            if (!seen.Contains(key))
            {
                errors.Add(new UpdaterConfigurationIssue(
                    "CONFIG_REQUIRED", key, "Required Updater configuration field is missing."));
            }
        }

        if (errors.Count != 0)
        {
            return new UpdaterConfigurationValidation(1, errors);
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
            var configKey = property.Value.GetProperty("configurationKey").GetString()!;
            values.Add(configKey, value);
            defaults.Add(new UpdaterConfigurationDefault(property.Name, value));
        }

        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(values)
                .Build();

            _ = UpdaterApplicationConfiguration.Read(configuration);
            UpdaterApplicationConfiguration.ValidateInstalledDependencies(configuration);

            return new UpdaterConfigurationValidation(0, [], defaults, values);
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or ArgumentException or FormatException or OverflowException
            or RustServer.Updater.Api.Applications.ApplicationRegistryConfigurationException
            or RustServer.Updater.Api.Applications.ApplicationRegistrationValidationException
            or Microsoft.Extensions.Options.OptionsValidationException)
        {
            // No credential values or configuration-file contents are included in errors.
            return new UpdaterConfigurationValidation(
                1,
                [new UpdaterConfigurationIssue("CONFIG_INVALID", "configuration", exception.Message)],
                defaults);
        }
    }

    private static UpdaterConfigurationValidation Failure(
        int code,
        string errorCode,
        string field,
        string message)
    {
        return new UpdaterConfigurationValidation(
            code,
            [new UpdaterConfigurationIssue(errorCode, field, message)]);
    }
}
