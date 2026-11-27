using System.Text.Json;
using RustServer.Updater.Api.Cli;

namespace RustServer.Updater.Launcher.Cli;

public static class UpdaterCommandDispatcher
{
    public static async Task<UpdaterCommandResult> DispatchAsync(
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
                  RustServer.Updater.Launcher --config PATH
                  RustServer.Updater.Launcher config <command> [options]
                  RustServer.Updater.Launcher --version
                  RustServer.Updater.Launcher --help

                Commands:
                  config validate --file PATH [--format text|json]   Validate Updater ENV without starting services
                  config schema --format json                      Print the application configuration schema

                Options:
                  --config PATH   Validate ENV file and start the Updater API
                  --version       Print the installed application build version
                  --help          Display this help

                Examples:
                  RustServer.Updater.Launcher config schema --format json
                  RustServer.Updater.Launcher config validate --file /etc/rustserver/updater.env --format json
                  RustServer.Updater.Launcher --config /etc/rustserver/updater.env
                """);
            return new UpdaterCommandResult(0);
        }

        if (args is ["--version"])
        {
            await output.WriteLineAsync(UpdaterBuildVersion.GetVersion());
            return new UpdaterCommandResult(0);
        }

        if (args.Length > 0 && args[0] == "config")
        {
            return await HandleConfigurationAsync(args[1..], output, error);
        }

        if (args is ["--config", var path] && !string.IsNullOrWhiteSpace(path))
        {
            var validation = UpdaterConfigurationContract.ValidateFile(path);

            if (validation.ExitCode != 0)
            {
                await WriteValidationAsync(validation, path, "text", output, error);
                return new UpdaterCommandResult(validation.ExitCode);
            }

            return new UpdaterCommandResult(null, validation.Configuration);
        }

        await error.WriteLineAsync("Unknown or incomplete command. Use --help for usage.");
        return new UpdaterCommandResult(2);
    }

    private static async Task<UpdaterCommandResult> HandleConfigurationAsync(
        string[] args,
        TextWriter output,
        TextWriter error)
    {
        if (args is [] or ["--help"])
        {
            await output.WriteLineAsync(
                """
                Usage: RustServer.Updater.Launcher config <command> [options]

                Commands:
                  validate    Validate a persistent ENV file without side effects
                  schema      Display the packaged application schema

                Run 'config validate --help' or 'config schema --help' for details.
                """);
            return new UpdaterCommandResult(0);
        }

        if (args is ["validate", "--help"])
        {
            await output.WriteLineAsync(
                """
                Usage: RustServer.Updater.Launcher config validate --file PATH [--format text|json]

                  --file PATH       Required persistent Updater ENV path
                  --format FORMAT   text (default) or json
                  --help            Display this help
                """);
            return new UpdaterCommandResult(0);
        }

        if (args is ["schema", "--help"])
        {
            await output.WriteLineAsync(
                """
                Usage: RustServer.Updater.Launcher config schema --format json

                  --format json   Print the packaged JSON schema
                  --help          Display this help
                """);
            return new UpdaterCommandResult(0);
        }

        if (args is ["schema"] or ["schema", "--format", "json"])
        {
            try
            {
                await output.WriteLineAsync(UpdaterConfigurationContract.ReadSchema());
                return new UpdaterCommandResult(0);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                await error.WriteLineAsync("The Updater configuration schema is unreadable.");
                return new UpdaterCommandResult(2);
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
                    return new UpdaterCommandResult(2);
                }
            }

            if (string.IsNullOrWhiteSpace(file) || format is not ("text" or "json"))
            {
                await error.WriteLineAsync("Specify --file PATH and optional --format text|json.");
                return new UpdaterCommandResult(2);
            }

            var validation = UpdaterConfigurationContract.ValidateFile(file);
            await WriteValidationAsync(validation, file, format, output, error);
            return new UpdaterCommandResult(validation.ExitCode);
        }

        await error.WriteLineAsync("Invalid config command. Use 'config --help'.");
        return new UpdaterCommandResult(2);
    }

    private static async Task WriteValidationAsync(
        UpdaterConfigurationValidation validation,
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
                valid = validation.ExitCode == 0,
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

        if (validation.ExitCode == 0)
        {
            await output.WriteLineAsync($"Configuration is valid: {file}.");

            foreach (var selected in defaults)
            {
                await output.WriteLineAsync($"Default applied: {selected.Field}={selected.Value}");
            }

            return;
        }

        foreach (var issue in validation.Errors)
        {
            await error.WriteLineAsync($"{issue.Code} [{issue.Field}]: {issue.Message}");
        }
    }
}
