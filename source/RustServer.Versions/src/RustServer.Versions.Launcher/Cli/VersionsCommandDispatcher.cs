using System.Text.Json;
using RustServer.Versions.Api.Cli;

namespace RustServer.Versions.Launcher.Cli;

/// <summary>
/// CLI entry point; runs before ASP.NET initialization and never starts hosted services.
/// </summary>
public static class VersionsCommandDispatcher
{
    public static async Task<VersionsCommandResult> DispatchAsync(
        string[] args,
        TextWriter? output = null,
        TextWriter? error = null)
    {
        output ??= Console.Out;
        error ??= Console.Error;

        if (args.Length == 0)
        {
            // Existing systemd/ASP.NET test hosts still start through their current environment.
            return new VersionsCommandResult(null);
        }

        if (args is ["--help"] or ["-h"])
        {
            await output.WriteLineAsync(
                """
                Usage:
                  RustServer.Versions.Launcher --config PATH
                  RustServer.Versions.Launcher config <command> [options]
                  RustServer.Versions.Launcher --version
                  RustServer.Versions.Launcher --help

                Commands:
                  config validate --file PATH [--format text|json]  Validate shared topology ENV (read-only)
                  config schema --format json                    Print the application configuration schema

                Options:
                  --config PATH  Start the Versions API using the specified configuration file
                  --version      Show the application's build version
                  --help         Show help without starting the server

                Examples:
                  RustServer.Versions.Launcher config schema --format json
                  RustServer.Versions.Launcher config validate --file /etc/rustserver/topology.env --format json
                  RustServer.Versions.Launcher --config /etc/rustserver/topology.env
                """);
            return new VersionsCommandResult(0);
        }

        if (args is ["--version"])
        {
            await output.WriteLineAsync(VersionsBuildVersion.GetDisplayVersion());
            return new VersionsCommandResult(0);
        }

        if (args[0] == "config")
        {
            return await HandleConfigAsync(args[1..], output, error);
        }

        if (args is ["--config", var path] && !string.IsNullOrWhiteSpace(path))
        {
            var validation = VersionsConfigurationContract.ValidateFile(path);
            if (validation.FailureCode != 0)
            {
                await WriteDiagnosticsAsync(validation, path, "text", output, error);
                return new VersionsCommandResult(validation.FailureCode);
            }

            return new VersionsCommandResult(null, validation.Configuration);
        }

        await error.WriteLineAsync("Unknown or incomplete command. Use --help for usage.");
        return new VersionsCommandResult(2);
    }

    private static async Task<VersionsCommandResult> HandleConfigAsync(
        string[] args, TextWriter output, TextWriter error)
    {
        if (args is ["--help"] or [])
        {
            await output.WriteLineAsync(
                """
                Usage: RustServer.Versions.Launcher config <command> [options]

                Commands:
                  validate   Validate shared topology ENV without starting services
                  schema     Print the application-owned JSON configuration schema

                Use 'config validate --help' or 'config schema --help' for details.
                """);
            return new VersionsCommandResult(0);
        }

        if (args is ["validate", "--help"])
        {
            await output.WriteLineAsync(
                "Usage: RustServer.Versions.Launcher config validate --file PATH [--format text|json]\n" +
                "  --file PATH    Required topology ENV file\n" +
                "  --format      text (default) or json\n" +
                "  --help        Show this help without reading files");
            return new VersionsCommandResult(0);
        }

        if (args is ["schema", "--help"])
        {
            await output.WriteLineAsync(
                "Usage: RustServer.Versions.Launcher config schema --format json\n" +
                "  --format json  Output the current configuration contract\n" +
                "  --help         Show this help without reading files");
            return new VersionsCommandResult(0);
        }

        if (args is ["schema"] or ["schema", "--format", "json"])
        {
            try
            {
                await output.WriteLineAsync(VersionsConfigurationContract.GetSchemaJson());
                return new VersionsCommandResult(0);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                await error.WriteLineAsync("The packaged Versions configuration schema is unavailable.");
                return new VersionsCommandResult(2);
            }
        }

        if (args.Length >= 1 && args[0] == "validate")
        {
            string? file = null;
            var format = "text";
            var formatSpecified = false;
            for (var i = 1; i < args.Length; i++)
            {
                if (args[i] == "--file" && i + 1 < args.Length && file is null)
                {
                    file = args[++i];
                }
                else if (args[i] == "--format" && i + 1 < args.Length && !formatSpecified)
                {
                    format = args[++i];
                    formatSpecified = true;
                }
                else
                {
                    await error.WriteLineAsync("Invalid validate arguments. Use 'config validate --help'.");
                    return new VersionsCommandResult(2);
                }
            }

            if (string.IsNullOrWhiteSpace(file) || (format is not ("text" or "json")))
            {
                await error.WriteLineAsync("A --file PATH and --format text|json are required/allowed.");
                return new VersionsCommandResult(2);
            }

            var validation = VersionsConfigurationContract.ValidateFile(file);
            await WriteDiagnosticsAsync(validation, file, format, output, error);
            return new VersionsCommandResult(validation.FailureCode);
        }

        await error.WriteLineAsync("Invalid config command. Use 'config --help'.");
        return new VersionsCommandResult(2);
    }

    private static async Task WriteDiagnosticsAsync(
        ConfigurationValidation validation,
        string file, string format, TextWriter output, TextWriter error)
    {
        if (format == "json")
        {
            await output.WriteLineAsync(JsonSerializer.Serialize(new
            {
                valid = validation.FailureCode == 0,
                file,
                errors = validation.Errors.Select(x => new { code = x.Code, field = x.Field, message = x.Message }),
                warnings = Array.Empty<object>(),
                defaults = Array.Empty<object>()
            }, new JsonSerializerOptions { WriteIndented = true }));
            return;
        }

        if (validation.FailureCode == 0)
        {
            await output.WriteLineAsync($"Configuration is valid: {file}. No defaults were applied.");
        }
        else
        {
            foreach (var issue in validation.Errors)
            {
                await error.WriteLineAsync($"{issue.Code} [{issue.Field}]: {issue.Message}");
            }
        }
    }
}
