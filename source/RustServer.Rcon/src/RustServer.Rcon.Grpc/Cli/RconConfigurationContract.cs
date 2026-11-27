using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace RustServer.Rcon.Grpc.Cli;

/// <summary>
/// Reads the shared topology ENV and reuses the gRPC host's existing value validators.
/// </summary>
public static class RconConfigurationContract
{
    private static string SchemaPath =>
        Path.Combine(AppContext.BaseDirectory, "configuration", "rcon.schema.json");

    public static string GetSchemaJson()
    {
        return File.ReadAllText(SchemaPath);
    }

    public static RconConfigurationValidation ValidateFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Failure(2, "CONFIG_FILE", "file", "A topology ENV file path is required.");
        }

        string[] lines;

        try
        {
            lines = File.ReadAllLines(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            return Failure(2, "CONFIG_FILE", "file", "Cannot read the specified topology ENV file.");
        }

        try
        {
            using var schema = JsonDocument.Parse(GetSchemaJson());
            return ValidateLines(lines, schema.RootElement);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return Failure(2, "CONFIG_SCHEMA", "schema", "The packaged RCON schema is unavailable or invalid.");
        }
    }

    private static RconConfigurationValidation ValidateLines(IReadOnlyList<string> lines, JsonElement schema)
    {
        var errors = new List<RconConfigurationIssue>();
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var properties = schema.GetProperty("properties");
        var patterns = schema.GetProperty("patternProperties")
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
                errors.Add(new RconConfigurationIssue(
                    "CONFIG_SYNTAX", $"line:{index + 1}", "Expected KEY=VALUE."));
                continue;
            }

            var key = line[..separator];
            var value = line[(separator + 1)..].Trim();

            if (!Regex.IsMatch(key, @"\A[A-Z_][A-Z0-9_]*\z"))
            {
                errors.Add(new RconConfigurationIssue(
                    "CONFIG_SYNTAX", $"line:{index + 1}", "Topology keys must be uppercase identifiers."));
                continue;
            }

            if (!seen.Add(key))
            {
                errors.Add(new RconConfigurationIssue(
                    "CONFIG_DUPLICATE", key, "Duplicate topology field."));
                continue;
            }

            var isRconField = properties.TryGetProperty(key, out _);
            var isSharedField = patterns.Any(pattern => pattern.IsMatch(key));

            if (!isRconField && !isSharedField)
            {
                errors.Add(new RconConfigurationIssue(
                    "CONFIG_UNKNOWN", key, "Unsupported field in shared topology ENV."));
                continue;
            }

            if (value.StartsWith('"') || value.StartsWith('\''))
            {
                errors.Add(new RconConfigurationIssue(
                    "CONFIG_SYNTAX", key, "Topology values must be unquoted."));
                continue;
            }

            if (!isRconField)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add(new RconConfigurationIssue(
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
                errors.Add(new RconConfigurationIssue(
                    "CONFIG_REQUIRED", key, "Required RCON topology field is missing."));
            }
        }

        if (errors.Count > 0)
        {
            return new RconConfigurationValidation(1, errors);
        }

        try
        {
            // Match existing ASP.NET configuration precedence without constructing the web host.
            // The RCON password remains the existing systemd-provided credential.
            var configuration = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: true)
                .AddEnvironmentVariables()
                .AddInMemoryCollection(values)
                .Build();

            RconGrpcConfiguration.CreateRconOptions(configuration);
            RconGrpcConfiguration.CreateListenerOptions(configuration);

            return new RconConfigurationValidation(0, [], values);
        }
        catch (RustServerRconConfigurationException exception)
        {
            return InvalidConfiguration(exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            return InvalidConfiguration(exception.Message);
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException)
        {
            return Failure(1, "CONFIG_INVALID", "configuration", "A configuration value has an invalid type or format.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Failure(2, "CONFIG_FILE", "configuration", "Cannot read application configuration defaults.");
        }
    }

    private static RconConfigurationValidation InvalidConfiguration(string message)
    {
        var match = Regex.Match(message, "'(?<field>[^']+)'");
        var field = match.Success ? match.Groups["field"].Value : "configuration";
        return Failure(1, "CONFIG_INVALID", field, message);
    }

    private static RconConfigurationValidation Failure(int code, string kind, string field, string message)
    {
        return new RconConfigurationValidation(code, [new RconConfigurationIssue(kind, field, message)]);
    }
}
