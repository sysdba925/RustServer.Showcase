using System.Text.Json;

namespace RustServer.Snapshots.Launcher.Cli;

public static class SnapshotsCommandDispatcher
{
    public static async Task<SnapshotsCommandResult> DispatchAsync(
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
                  RustServer.Snapshots.Launcher --config PATH
                  RustServer.Snapshots.Launcher config <command> [options]
                  RustServer.Snapshots.Launcher --version
                  RustServer.Snapshots.Launcher --help

                Commands:
                  config validate --file PATH [--format text|json]  Validate configuration ENV (read-only)
                  config schema --format json                     Display the configuration schema

                Options:
                  --config PATH   Start the Snapshots API using the specified ENV configuration file
                  --version       Display the installed application build version
                  --help          Display help without starting the API

                Examples:
                  RustServer.Snapshots.Launcher config schema --format json
                  RustServer.Snapshots.Launcher config validate --file /etc/rustserver/snapshots.env --format json
                  RustServer.Snapshots.Launcher --config /etc/rustserver/snapshots.env
                """);
            return new SnapshotsCommandResult(0);
        }

        if (args is ["--version"])
        {
            await output.WriteLineAsync(SnapshotsBuildVersion.GetDisplayVersion());
            return new SnapshotsCommandResult(0);
        }

        if (args.Length > 0 && args[0] == "config")
        {
            return await HandleConfigAsync(args[1..], output, error);
        }

        if (args is ["--config", var path] && !string.IsNullOrWhiteSpace(path))
        {
            var validation = SnapshotsConfigurationContract.ValidateFile(path);

            if (validation.FailureCode != 0)
            {
                await WriteDiagnosticsAsync(validation, path, "text", output, error);
                return new SnapshotsCommandResult(validation.FailureCode);
            }

            return new SnapshotsCommandResult(null, validation.Configuration);
        }

        await error.WriteLineAsync("Unknown or incomplete command. Use --help for usage.");
        return new SnapshotsCommandResult(2);
    }

    private static async Task<SnapshotsCommandResult> HandleConfigAsync(
        string[] args,
        TextWriter output,
        TextWriter error)
    {
        if (args is [] or ["--help"])
        {
            await output.WriteLineAsync(
                """
                Usage: RustServer.Snapshots.Launcher config <command> [options]

                Commands:
                  validate   Validate application ENV without starting hosted services
                  schema     Print the application's JSON configuration schema

                Use 'config validate --help' or 'config schema --help' for details.
                """);
            return new SnapshotsCommandResult(0);
        }

        if (args is ["validate", "--help"])
        {
            await output.WriteLineAsync(
                """
                Usage: RustServer.Snapshots.Launcher config validate --file PATH [--format text|json]
                  --file PATH       Required Snapshots configuration ENV file
                  --format FORMAT   text (default) or json
                  --help            Show this help without reading files
                """);
            return new SnapshotsCommandResult(0);
        }

        if (args is ["schema", "--help"])
        {
            await output.WriteLineAsync(
                """
                Usage: RustServer.Snapshots.Launcher config schema --format json
                  --format json   Show the packaged Snapshots schema
                  --help          Show this help without reading files
                """);
            return new SnapshotsCommandResult(0);
        }

        if (args is ["schema"] or ["schema", "--format", "json"])
        {
            try
            {
                await output.WriteLineAsync(SnapshotsConfigurationContract.GetSchemaJson());
                return new SnapshotsCommandResult(0);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                or JsonException)
            {
                await error.WriteLineAsync("The packaged Snapshots configuration schema is unavailable.");
                return new SnapshotsCommandResult(2);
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
                    return new SnapshotsCommandResult(2);
                }
            }

            if (string.IsNullOrWhiteSpace(file) || format is not ("text" or "json"))
            {
                await error.WriteLineAsync("Specify --file PATH and optional --format text|json.");
                return new SnapshotsCommandResult(2);
            }

            var validation = SnapshotsConfigurationContract.ValidateFile(file);
            await WriteDiagnosticsAsync(validation, file, format, output, error);
            return new SnapshotsCommandResult(validation.FailureCode);
        }

        await error.WriteLineAsync("Invalid config command. Use 'config --help'.");
        return new SnapshotsCommandResult(2);
    }

    private static async Task WriteDiagnosticsAsync(
        SnapshotsConfigurationValidation validation,
        string file,
        string format,
        TextWriter output,
        TextWriter error)
    {
        var defaults = validation.Defaults ?? [];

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
                defaults = defaults.Select(value => new
                {
                    field = value.Field,
                    value = value.Value
                })
            }, new JsonSerializerOptions
            {
                WriteIndented = true
            }));
            return;
        }

        if (validation.FailureCode == 0)
        {
            await output.WriteLineAsync($"Configuration is valid: {file}.");

            foreach (var value in defaults)
            {
                await output.WriteLineAsync($"Default applied: {value.Field}={value.Value}");
            }

            return;
        }

        foreach (var issue in validation.Errors)
        {
            await error.WriteLineAsync($"{issue.Code} [{issue.Field}]: {issue.Message}");
        }
    }
}
