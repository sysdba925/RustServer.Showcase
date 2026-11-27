using System.Text.Json;
using RustServer.Plugins.Cli;

namespace RustServer.Plugins.Launcher.Cli;

/// <summary>
/// Routes CLI commands before the web host is created.
/// </summary>
public static class PluginsCommandDispatcher
{
    public static async Task<PluginsCommandResult> DispatchAsync(
        string[] args,
        TextWriter? output = null,
        TextWriter? error = null)
    {
        output ??= Console.Out;
        error ??= Console.Error;

        // Retain previous direct execution and test-host behavior.
        if (args.Length == 0)
        {
            return new PluginsCommandResult(null);
        }

        if (args is ["--help"] or ["-h"])
        {
            await output.WriteLineAsync(
                """
                Usage:
                  RustServer.Plugins.Launcher --config PATH
                  RustServer.Plugins.Launcher config <command> [options]
                  RustServer.Plugins.Launcher --version
                  RustServer.Plugins.Launcher --help

                Commands:
                  config validate --file PATH [--format text|json]  Validate ENV configuration (read-only)
                  config schema --format json                     Print the application schema

                Options:
                  --config PATH  Start Plugins API using the supplied configuration file
                  --version      Display embedded Launcher build version
                  --help         Print help without starting the server

                Examples:
                  RustServer.Plugins.Launcher config schema --format json
                  RustServer.Plugins.Launcher config validate --file /etc/rustserver/topology.env --format json
                  RustServer.Plugins.Launcher --config /etc/rustserver/topology.env
                """);

            return new PluginsCommandResult(0);
        }

        if (args is ["--version"])
        {
            await output.WriteLineAsync(PluginsBuildVersion.GetDisplayVersion());
            return new PluginsCommandResult(0);
        }

        if (args[0] == "config")
        {
            return await HandleConfigAsync(args[1..], output, error);
        }

        if (args is ["--config", var file] && !string.IsNullOrWhiteSpace(file))
        {
            var validation = PluginsConfigurationContract.ValidateFile(file);

            if (validation.FailureCode != 0)
            {
                await WriteDiagnosticsAsync(validation, file, "text", output, error);
                return new PluginsCommandResult(validation.FailureCode);
            }

            return new PluginsCommandResult(null, validation.Configuration);
        }

        await error.WriteLineAsync("Unknown or incomplete command. Use --help for usage.");
        return new PluginsCommandResult(2);
    }

    private static async Task<PluginsCommandResult> HandleConfigAsync(
        string[] args,
        TextWriter output,
        TextWriter error)
    {
        if (args is [] or ["--help"])
        {
            await output.WriteLineAsync(
                """
                Usage: RustServer.Plugins.Launcher config <command> [options]

                Commands:
                  validate  Validate ENV configuration without starting services
                  schema    Display the application-owned JSON schema

                Use 'config validate --help' or 'config schema --help' for details.
                """);

            return new PluginsCommandResult(0);
        }

        if (args is ["validate", "--help"])
        {
            await output.WriteLineAsync(
                """
                Usage: RustServer.Plugins.Launcher config validate --file PATH [--format text|json]
                  --file PATH    Required ENV configuration file
                  --format      text (default) or json
                  --help        Show command help
                """);

            return new PluginsCommandResult(0);
        }

        if (args is ["schema", "--help"])
        {
            await output.WriteLineAsync(
                """
                Usage: RustServer.Plugins.Launcher config schema [--format json]
                  --format json  Output the current configuration schema
                  --help         Show command help
                """);

            return new PluginsCommandResult(0);
        }

        if (args is ["schema"] or ["schema", "--format", "json"])
        {
            try
            {
                await output.WriteLineAsync(PluginsConfigurationContract.GetSchemaJson());
                return new PluginsCommandResult(0);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
                await error.WriteLineAsync(
                    "The packaged Plugins configuration schema is unavailable.");
                return new PluginsCommandResult(2);
            }
        }

        if (args[0] == "validate")
        {
            string? file = null;
            var format = "text";
            var formatSeen = false;

            for (var i = 1; i < args.Length; i++)
            {
                if (args[i] == "--file" && i + 1 < args.Length && file is null)
                {
                    file = args[++i];
                }
                else if (args[i] == "--format" && i + 1 < args.Length && !formatSeen)
                {
                    format = args[++i];
                    formatSeen = true;
                }
                else
                {
                    await error.WriteLineAsync(
                        "Invalid validate arguments. Use 'config validate --help'.");
                    return new PluginsCommandResult(2);
                }
            }

            if (string.IsNullOrWhiteSpace(file) || format is not ("text" or "json"))
            {
                await error.WriteLineAsync(
                    "Required: --file PATH. Allowed: --format text|json.");
                return new PluginsCommandResult(2);
            }

            var validation = PluginsConfigurationContract.ValidateFile(file);
            await WriteDiagnosticsAsync(validation, file, format, output, error);

            return new PluginsCommandResult(validation.FailureCode);
        }

        await error.WriteLineAsync("Invalid config command. Use 'config --help'.");
        return new PluginsCommandResult(2);
    }

    private static async Task WriteDiagnosticsAsync(
        ConfigurationValidation validation,
        string file,
        string format,
        TextWriter output,
        TextWriter error)
    {
        if (format == "json")
        {
            var result = new
            {
                valid = validation.FailureCode == 0,
                file,
                errors = validation.Errors.Select(issue => new
                {
                    code = issue.Code,
                    field = issue.Field,
                    message = issue.Message
                }),
                warnings = Array.Empty<object>(),
                defaults = validation.Defaults ?? new Dictionary<string, string>()
            };

            var options = new JsonSerializerOptions
            {
                WriteIndented = true
            };

            await output.WriteLineAsync(JsonSerializer.Serialize(result, options));
            return;
        }

        if (validation.FailureCode == 0)
        {
            await output.WriteLineAsync($"Configuration is valid: {file}.");

            foreach (var item in validation.Defaults ?? new Dictionary<string, string>())
            {
                await output.WriteLineAsync($"Default applied: {item.Key}={item.Value}");
            }
        }
        else
        {
            foreach (var issue in validation.Errors)
            {
                await error.WriteLineAsync(
                    $"{issue.Code} [{issue.Field}]: {issue.Message}");
            }
        }
    }
}
