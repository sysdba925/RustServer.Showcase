using Microsoft.Extensions.Logging;
using System.Text.Json;
using RustServer.Control.Infrastructure.NetworkAccess;
using RustServer.Control.Infrastructure.Processes;

using RustServer.Control.Api.Cli;

namespace RustServer.Control.Launcher.Cli;

/// <summary>CLI entry point; runs before ASP.NET initialization and never starts hosted services.</summary>
public static class ControlCommandDispatcher
{
    public static async Task<ControlCommandResult> DispatchAsync(
        string[] args,
        TextWriter? output = null,
        TextWriter? error = null)
    {
        output ??= Console.Out;
        error ??= Console.Error;

        if (args.Length == 0)
        {
            // Existing systemd/ASP.NET test hosts still start through their current environment.
            return new ControlCommandResult(null);
        }

        if (args is ["--network-access-helper"])
        {
            await RunNetworkAccessHelperAsync();
            return new ControlCommandResult(0);
        }

        if (args is ["--help"] or ["-h"])
        {
            await output.WriteLineAsync(
                """
                Usage:
                  RustServer.Control.Launcher --config PATH
                  RustServer.Control.Launcher config <command> [options]
                  RustServer.Control.Launcher --version
                  RustServer.Control.Launcher --help

                Commands:
                  config validate --file PATH [--format text|json]  Validate shared topology ENV (read-only)
                  config schema --format json                    Print the application configuration schema

                Options:
                  --config PATH  Start the Control API using the specified configuration file
                  --version      Show the application's build version
                  --help         Show help without starting the server

                Examples:
                  RustServer.Control.Launcher config schema --format json
                  RustServer.Control.Launcher config validate --file /etc/rustserver/topology.env --format json
                  RustServer.Control.Launcher --config /etc/rustserver/topology.env
                """);
            return new ControlCommandResult(0);
        }

        if (args is ["--version"])
        {
            await output.WriteLineAsync(ControlBuildVersion.GetDisplayVersion());
            return new ControlCommandResult(0);
        }

        if (args[0] == "config")
        {
            return await HandleConfigAsync(args[1..], output, error);
        }

        if (args is ["--config", var path] && !string.IsNullOrWhiteSpace(path))
        {
            var validation = ControlConfigurationContract.ValidateFile(path);
            if (validation.FailureCode != 0)
            {
                await WriteDiagnosticsAsync(validation, path, "text", output, error);
                return new ControlCommandResult(validation.FailureCode);
            }

            return new ControlCommandResult(null, validation.Configuration);
        }

        await error.WriteLineAsync("Unknown or incomplete command. Use --help for usage.");
        return new ControlCommandResult(2);
    }

    private static async Task<ControlCommandResult> HandleConfigAsync(
        string[] args, TextWriter output, TextWriter error)
    {
        if (args is ["--help"] or [])
        {
            await output.WriteLineAsync(
                """
                Usage: RustServer.Control.Launcher config <command> [options]

                Commands:
                  validate   Validate shared topology ENV without starting services
                  schema     Print the application-owned JSON configuration schema

                Use 'config validate --help' or 'config schema --help' for details.
                """);
            return new ControlCommandResult(0);
        }

        if (args is ["validate", "--help"])
        {
            await output.WriteLineAsync(
                "Usage: RustServer.Control.Launcher config validate --file PATH [--format text|json]\n" +
                "  --file PATH    Required topology ENV file\n" +
                "  --format      text (default) or json\n" +
                "  --help        Show this help without reading files");
            return new ControlCommandResult(0);
        }

        if (args is ["schema", "--help"])
        {
            await output.WriteLineAsync(
                "Usage: RustServer.Control.Launcher config schema --format json\n" +
                "  --format json  Output the current configuration contract\n" +
                "  --help         Show this help without reading files");
            return new ControlCommandResult(0);
        }

        if (args is ["schema"] or ["schema", "--format", "json"])
        {
            try
            {
                await output.WriteLineAsync(ControlConfigurationContract.GetSchemaJson());
                return new ControlCommandResult(0);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                await error.WriteLineAsync("The packaged Control configuration schema is unavailable.");
                return new ControlCommandResult(2);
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
                    return new ControlCommandResult(2);
                }
            }

            if (string.IsNullOrWhiteSpace(file) || (format is not ("text" or "json")))
            {
                await error.WriteLineAsync("A --file PATH and --format text|json are required/allowed.");
                return new ControlCommandResult(2);
            }

            var validation = ControlConfigurationContract.ValidateFile(file);
            await WriteDiagnosticsAsync(validation, file, format, output, error);
            return new ControlCommandResult(validation.FailureCode);
        }

        await error.WriteLineAsync("Invalid config command. Use 'config --help'.");
        return new ControlCommandResult(2);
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

    private static async Task RunNetworkAccessHelperAsync()
    {
        using var shutdown = new CancellationTokenSource();
        using var loggerFactory = Microsoft.Extensions.Logging.LoggerFactory.Create(
            logging => logging.AddSimpleConsole());
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            shutdown.Cancel();
        };
        var socketPath = Environment.GetEnvironmentVariable("NetworkAccess__HelperSocketPath");
        socketPath = string.IsNullOrWhiteSpace(socketPath)
            ? NetworkAccessOptions.DefaultHelperSocketPath
            : socketPath;
        var configurator = new NftablesNetworkConfigurator(
            new SystemProcessExecutor(),
            loggerFactory.CreateLogger<NftablesNetworkConfigurator>());
        var helperHost = new NetworkAccessHelperHost(
            socketPath, configurator,
            loggerFactory.CreateLogger<NetworkAccessHelperHost>());
        await helperHost.RunAsync(shutdown.Token);
    }
}

