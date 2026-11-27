using System.Globalization;
using System.Text.Json;

namespace RustServer.PluginCatalog.Api.Cli;

/// <summary>Reads the packaged ENV schema and validates a configuration file without side effects.</summary>
public static class PluginCatalogConfigurationContract
{
    private static string SchemaPath =>
        Path.Combine(AppContext.BaseDirectory, "configuration", "plugin-catalog.schema.json");

    public static string GetSchemaJson() => File.ReadAllText(SchemaPath);

    public static ConfigurationValidation ValidateFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return new(2, [new ConfigurationIssue("CONFIG_FILE", "file", "A file path is required.")]);

        string contents;
        try
        {
            contents = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            return new(2, [new ConfigurationIssue("CONFIG_FILE", "file", "Cannot read the configuration file.")]);
        }

        JsonDocument schema;
        try
        {
            schema = JsonDocument.Parse(GetSchemaJson());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new(2, [new ConfigurationIssue("CONFIG_SCHEMA", "schema", "Packaged configuration schema is unavailable.")]);
        }

        using (schema)
        {
            var properties = schema.RootElement.GetProperty("properties");
            var required = schema.RootElement.GetProperty("required");
            var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            var errors = new List<ConfigurationIssue>();
            var defaults = new List<ConfigurationDefault>();
            var lineNumber = 0;

            foreach (var line in contents.Split('\n'))
            {
                lineNumber++;
                var entry = line.TrimEnd('\r');
                if (string.IsNullOrWhiteSpace(entry) || entry.TrimStart().StartsWith('#'))
                    continue;

                var separator = entry.IndexOf('=');
                if (separator <= 0 || entry[..separator].Any(c =>
                    !(char.IsAsciiLetterOrDigit(c) || c == '_')))
                {
                    errors.Add(new("CONFIG_SYNTAX", $"line:{lineNumber}", "Expected KEY=VALUE with a simple unquoted key."));
                    continue;
                }

                // Normalize existing mixed-case ENV keys to the canonical uppercase schema names.
                var key = entry[..separator].ToUpperInvariant();
                var value = entry[(separator + 1)..];
                if (value.StartsWith('"') || value.StartsWith('\'') || value.Contains('\0'))
                {
                    errors.Add(new("CONFIG_SYNTAX", key, "Quoted values and NUL characters are not supported; use an unquoted value."));
                    continue;
                }

                if (values.ContainsKey(key))
                {
                    errors.Add(new("CONFIG_DUPLICATE", key, "Duplicate configuration field."));
                    continue;
                }

                values.Add(key, value);
                if (!properties.TryGetProperty(key, out var definition))
                {
                    errors.Add(new("CONFIG_UNKNOWN", key, "Unsupported configuration field."));
                    continue;
                }

                if (definition.GetProperty("type").GetString() == "integer")
                {
                    if (!ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                    {
                        errors.Add(new("CONFIG_TYPE", key, "Expected an unsigned decimal integer."));
                        continue;
                    }
                    if ((definition.TryGetProperty("minimum", out var min) && number < min.GetUInt64()) ||
                        (definition.TryGetProperty("maximum", out var max) && number > max.GetUInt64()))
                    {
                        errors.Add(new("CONFIG_INVALID", key, "Value is outside the declared numeric range."));
                    }
                }
                else if (definition.TryGetProperty("enum", out var allowed) &&
                    !allowed.EnumerateArray().Any(item =>
                        string.Equals(item.GetString(), value, StringComparison.OrdinalIgnoreCase)))
                {
                    errors.Add(new("CONFIG_INVALID", key, "Value is not supported by the schema."));
                }
                else if (string.IsNullOrWhiteSpace(value))
                {
                    errors.Add(new("CONFIG_INVALID", key, "Value must not be empty."));
                }
            }

            foreach (var item in required.EnumerateArray())
            {
                var key = item.GetString()!;
                if (!values.ContainsKey(key))
                    errors.Add(new("CONFIG_REQUIRED", key, "Required configuration field is missing."));
            }

            foreach (var property in properties.EnumerateObject())
            {
                if (values.ContainsKey(property.Name) ||
                    !property.Value.TryGetProperty("default", out var defaultValue))
                    continue;

                var value = defaultValue.ValueKind == JsonValueKind.String
                    ? defaultValue.GetString()!
                    : defaultValue.GetRawText();
                values.Add(property.Name, value);
                defaults.Add(new ConfigurationDefault(property.Name, value));
            }

            if (errors.Count > 0)
                return new(1, errors);

            // ENV uses double underscores; IConfiguration uses colon-delimited section keys.
            var applicationValues = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in values)
                applicationValues.Add(item.Key.Replace("__", ":", StringComparison.Ordinal), item.Value);

            return new(0, [], applicationValues, defaults);
        }
    }
}
