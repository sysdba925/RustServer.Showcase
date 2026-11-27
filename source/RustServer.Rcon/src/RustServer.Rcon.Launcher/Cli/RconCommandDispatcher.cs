using System.Text.Json;
using RustServer.Rcon.Grpc.Cli;

namespace RustServer.Rcon.Launcher.Cli;

public static class RconCommandDispatcher
{
    public static async Task<RconCommandResult> DispatchAsync(
        string[] args,
        TextWriter? output = null,
        TextWriter? error = null)
    {
        output ??= Console.Out;
        error ??= Console.Error;

        if (args is ["--help"] or ["-h"])
        {
            await output.WriteLineAsync(
                """
                Usage:
                  RustServer.Rcon.Launcher --config PATH
                  RustServer.Rcon.Launcher config <command> [options]
                  RustServer.Rcon.Launcher --version
                  RustServer.Rcon.Launcher --help

                Commands:
                  config validate --file PATH [--format text|json]  Validate topology ENV without starting services
                  config schema --format json                    Print the RCON configuration schema

                Options:
                  --config PATH  Start RCON gRPC using the specified topology and existing RCON credential
                  --version      Print the compiled build version
                  --help         Show help without starting the server

                Examples:
                  RustServer.Rcon.Launcher config schema --format json
                  RustServer.Rcon.Launcher config validate --file /etc/rustserver/topology.env --format json
                  RustServer.Rcon.Launcher --config /etc/rustserver/topology.env
                """);
            return new RconCommandResult(0);
        }

        if (args is ["--version"])
        {
            await output.WriteLineAsync(RconBuildVersion.GetDisplayVersion());
            return new RconCommandResult(0);
        }

        if (args.Length > 0 && args[0] == "config")
        {
            return await HandleConfigAsync(args[1..], output, error);
        }

        if (args is ["--config", var path] && !string.IsNullOrWhiteSpace(path))
        {
            var validation = RconConfigurationContract.ValidateFile(path);

            if (validation.FailureCode != 0)
            {
                await WriteDiagnosticsAsync(validation, path, "text", output, error);
                return new RconCommandResult(validation.FailureCode);
            }

            return new RconCommandResult(null, validation.Configuration);
        }

        await error.WriteLineAsync("Unknown or incomplete command. Use --help for usage.");
        return new RconCommandResult(2);
    }

    private static async Task<RconCommandResult> HandleConfigAsync(
        string[] args,
        TextWriter output,
        TextWriter error)
    {
        if (args is [] or ["--help"])
        {
            await output.WriteLineAsync(
                """
                Usage: RustServer.Rcon.Launcher config <command> [options]
                  validate   Validate shared topology ENV (read-only)
                  schema     Print the packaged RCON configuration schema

                Use 'config validate --help' or 'config schema --help' for details.
                """);
            return new RconCommandResult(0);
        }

        if (args is ["validate", "--help"])
        {
            await output.WriteLineAsync(
                """
                Usage: RustServer.Rcon.Launcher config validate --file PATH [--format text|json]
                  --file PATH       Required shared topology ENV file
                  --format FORMAT   text (default) or json
                  --help            Show this help
                """);
            return new RconCommandResult(0);
        }

        if (args is ["schema", "--help"])
        {
            await output.WriteLineAsync(
                """
                Usage: RustServer.Rcon.Launcher config schema --format json
                  --format json   Print the packaged configuration schema
                  --help          Show this help
                """);
            return new RconCommandResult(0);
        }

        if (args is ["schema"] or ["schema", "--format", "json"])
        {
            try
            {
                await output.WriteLineAsync(RconConfigurationContract.GetSchemaJson());
                return new RconCommandResult(0);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                or JsonException)
            {
                await error.WriteLineAsync("The packaged RCON configuration schema is unavailable.");
                return new RconCommandResult(2);
            }
        }

        if (args.Length > 0 && args[0] == "validate")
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
                    return new RconCommandResult(2);
                }
            }

            if (string.IsNullOrWhiteSpace(file) || format is not ("text" or "json"))
            {
                await error.WriteLineAsync("Specify --file PATH and optional --format text|json.");
                return new RconCommandResult(2);
            }

            var validation = RconConfigurationContract.ValidateFile(file);
            await WriteDiagnosticsAsync(validation, file, format, output, error);
            return new RconCommandResult(validation.FailureCode);
        }

        await error.WriteLineAsync("Invalid config command. Use 'config --help'.");
        return new RconCommandResult(2);
    }

    private static async Task WriteDiagnosticsAsync(
        RconConfigurationValidation validation,
        string file,
        string format,
        TextWriter output,
        TextWriter error)
    {
        if (format == "json")
        {
            await output.WriteLineAsync(JsonSerializer.Serialize(new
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
                defaults = Array.Empty<object>()
            }, new JsonSerializerOptions
            {
                WriteIndented = true
            }));
            return;
        }

        if (validation.FailureCode == 0)
        {
            await output.WriteLineAsync($"Configuration is valid: {file}.");
            return;
        }

        foreach (var issue in validation.Errors)
        {
            await error.WriteLineAsync($"{issue.Code} [{issue.Field}]: {issue.Message}");
        }
    }
}
