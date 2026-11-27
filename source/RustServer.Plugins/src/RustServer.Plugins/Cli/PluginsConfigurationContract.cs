using System.Text.Json;
using System.Text.RegularExpressions;

namespace RustServer.Plugins.Cli;

/// <summary>
/// Reads a flat ENV file as data, validates it against the packaged schema, and
/// passes the resulting values to the same startup configuration provider.
/// No shell execution and no web-host creation occur during validation.
/// </summary>
public static class PluginsConfigurationContract
{
    private static string SchemaPath => Path.Combine(
        AppContext.BaseDirectory,
        "configuration",
        "plugins.schema.json");

    public static string GetSchemaJson()
    {
        return File.ReadAllText(SchemaPath);
    }

    public static ConfigurationValidation ValidateFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new ConfigurationValidation(
                2,
                [new ConfigurationIssue("CONFIG_FILE", "file", "An ENV file path is required.")]);
        }

        string contents;

        try
        {
            contents = File.ReadAllText(path);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new ConfigurationValidation(
                2,
                [new ConfigurationIssue("CONFIG_FILE", "file", "Cannot read the specified ENV configuration file.")]);
        }

        JsonDocument schema;

        try
        {
            schema = JsonDocument.Parse(GetSchemaJson());
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return new ConfigurationValidation(
                2,
                [new ConfigurationIssue("CONFIG_SCHEMA", "schema", "The packaged Plugins configuration schema is unavailable.")]);
        }

        using (schema)
        {
            var definitions = schema.RootElement.GetProperty("properties");
            var required = schema.RootElement.GetProperty("required");
            var errors = new List<ConfigurationIssue>();
            var values = new Dictionary<string, string?>(StringComparer.Ordinal);
            var defaults = new Dictionary<string, string>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);

            var lines = contents.Split('\n');

            for (var index = 0; index < lines.Length; index++)
            {
                var line = lines[index].Trim();

                if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';'))
                {
                    continue;
                }

                var separator = line.IndexOf('=');

                if (separator <= 0)
                {
                    errors.Add(new ConfigurationIssue(
                        "CONFIG_SYNTAX",
                        $"line:{index + 1}",
                        "Expected KEY=VALUE on a single line."));
                    continue;
                }

                var name = line[..separator].Trim();

                if (!Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_]*$"))
                {
                    errors.Add(new ConfigurationIssue(
                        "CONFIG_SYNTAX",
                        $"line:{index + 1}",
                        "Invalid ENV key. Expected a variable name followed by '='."));
                    continue;
                }

                if (!visited.Add(name))
                {
                    errors.Add(new ConfigurationIssue(
                        "CONFIG_DUPLICATE",
                        name,
                        "Duplicate ENV configuration key."));
                    continue;
                }

                if (!definitions.TryGetProperty(name, out var definition))
                {
                    errors.Add(new ConfigurationIssue(
                        "CONFIG_UNKNOWN",
                        name,
                        "Unsupported ENV configuration key."));
                    continue;
                }

                if (!TryParseValue(line[(separator + 1)..].Trim(), out var value))
                {
                    errors.Add(new ConfigurationIssue(
                        "CONFIG_SYNTAX",
                        name,
                        "Invalid ENV value. Use one-line unquoted text or a complete single/double-quoted value; escapes and inline comments are unsupported."));
                    continue;
                }

                // The published schema owns the accepted field types and constraints.
                var type = definition.GetProperty("type").GetString();

                if (type != "string")
                {
                    errors.Add(new ConfigurationIssue("CONFIG_TYPE", name, $"Expected {type}."));
                    continue;
                }

                if (definition.TryGetProperty("minLength", out var minimum)
                    && value.Length < minimum.GetInt32())
                {
                    errors.Add(new ConfigurationIssue(
                        "CONFIG_INVALID",
                        name,
                        "Configuration value must not be empty."));
                    continue;
                }

                values[name] = value;
            }

            foreach (var field in required.EnumerateArray())
            {
                var name = field.GetString()!;

                if (!visited.Contains(name))
                {
                    errors.Add(new ConfigurationIssue(
                        "CONFIG_REQUIRED",
                        name,
                        "Required configuration key is missing."));
                }
            }

            foreach (var field in definitions.EnumerateObject())
            {
                if (visited.Contains(field.Name)
                    || !field.Value.TryGetProperty("default", out var defaultValue))
                {
                    continue;
                }

                var value = defaultValue.GetString()!;
                values[field.Name] = value;
                defaults[field.Name] = value;
            }

            return errors.Count > 0
                ? new ConfigurationValidation(1, errors)
                : new ConfigurationValidation(0, [], values, defaults);
        }
    }

    private static bool TryParseValue(string input, out string value)
    {
        value = string.Empty;

        if (input.Length == 0)
        {
            return true;
        }

        if (input[0] is '\'' or '"')
        {
            var quote = input[0];

            if (input.Length < 2 || input[^1] != quote)
            {
                return false;
            }

            var inner = input[1..^1];

            if (inner.Contains(quote) || inner.Contains('\\'))
            {
                return false;
            }

            value = inner;
            return true;
        }

        // A strict subset of systemd EnvironmentFile syntax: no shell
        // interpolation, line continuations, escapes or inline comments.
        if (input.Contains('\\')
            || input.Contains('\'')
            || input.Contains('"')
            || input.Any(char.IsWhiteSpace))
        {
            return false;
        }

        value = input;
        return true;
    }
}
