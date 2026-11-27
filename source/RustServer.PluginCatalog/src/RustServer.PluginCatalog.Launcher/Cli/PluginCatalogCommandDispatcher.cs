using System.Text.Json;
using RustServer.PluginCatalog.Api.Cli;

namespace RustServer.PluginCatalog.Launcher.Cli;

/// <summary>Routes CLI commands without initializing ASP.NET or hosted services.</summary>
public static class PluginCatalogCommandDispatcher
{
    public static async Task<PluginCatalogCommandResult> DispatchAsync(
        string[] args, TextWriter? output = null, TextWriter? error = null)
    {
        output ??= Console.Out;
        error ??= Console.Error;

        if (args is ["--help"] or ["-h"])
        {
            await output.WriteLineAsync(
                """
                Usage:
                  RustServer.PluginCatalog.Launcher --config PATH
                  RustServer.PluginCatalog.Launcher config <command> [options]
                  RustServer.PluginCatalog.Launcher --version
                  RustServer.PluginCatalog.Launcher --help

                Commands:
                  config validate --file PATH [--format text|json]  Validate an ENV configuration (read-only)
                  config schema [--format json]                    Print the configuration schema

                Options:
                  --config PATH  Validate the file and launch the PluginCatalog API
                  --version      Display the embedded application build version
                  --help         Display help without starting the API

                Examples:
                  RustServer.PluginCatalog.Launcher config schema --format json
                  RustServer.PluginCatalog.Launcher config validate --file /etc/rustserver/plugin-catalog/plugin-catalog.env --format json
                  RustServer.PluginCatalog.Launcher --config /etc/rustserver/plugin-catalog/plugin-catalog.env
                """);
            return new(0);
        }

        if (args is ["--version"])
        {
            await output.WriteLineAsync(PluginCatalogBuildVersion.GetDisplayVersion());
            return new(0);
        }

        if (args is ["config", .. var options])
            return await HandleConfigAsync(options, output, error);

        if (args is ["--config", var path] && !string.IsNullOrWhiteSpace(path))
        {
            var validation = PluginCatalogConfigurationContract.ValidateFile(path);
            if (validation.FailureCode != 0)
            {
                await WriteValidationAsync(validation, path, "text", output, error);
                return new(validation.FailureCode);
            }

            return new(null, validation.Configuration);
        }

        await error.WriteLineAsync("Unknown or incomplete command. Use --help for usage.");
        return new(2);
    }

    private static async Task<PluginCatalogCommandResult> HandleConfigAsync(
        string[] args, TextWriter output, TextWriter error)
    {
        if (args is [] or ["--help"])
        {
            await output.WriteLineAsync(
                "Usage: RustServer.PluginCatalog.Launcher config <command> [options]\n" +
                "  validate   Validate an ENV configuration without starting the application\n" +
                "  schema     Print the application-owned JSON schema\n" +
                "Use 'config validate --help' or 'config schema --help' for details.");
            return new(0);
        }

        if (args is ["validate", "--help"])
        {
            await output.WriteLineAsync(
                "Usage: RustServer.PluginCatalog.Launcher config validate --file PATH [--format text|json]\n" +
                "  --file PATH    Required .env configuration file\n" +
                "  --format      text (default) or json\n" +
                "  --help        Display help without reading configuration");
            return new(0);
        }

        if (args is ["schema", "--help"])
        {
            await output.WriteLineAsync(
                "Usage: RustServer.PluginCatalog.Launcher config schema [--format json]\n" +
                "  --format json  Print the current versioned configuration contract\n" +
                "  --help         Display help without reading configuration");
            return new(0);
        }

        if (args is ["schema"] or ["schema", "--format", "json"])
        {
            try
            {
                await output.WriteLineAsync(PluginCatalogConfigurationContract.GetSchemaJson());
                return new(0);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                await error.WriteLineAsync("Packaged configuration schema is unavailable.");
                return new(2);
            }
        }

        if (args.Length > 0 && args[0] == "validate")
        {
            string? file = null;
            var format = "text";
            var hasFormat = false;
            for (var i = 1; i < args.Length; i++)
            {
                if (args[i] == "--file" && i + 1 < args.Length && file is null)
                    file = args[++i];
                else if (args[i] == "--format" && i + 1 < args.Length && !hasFormat)
                {
                    format = args[++i];
                    hasFormat = true;
                }
                else
                {
                    await error.WriteLineAsync("Invalid arguments. Use 'config validate --help'.");
                    return new(2);
                }
            }

            if (string.IsNullOrWhiteSpace(file) || (format is not ("text" or "json")))
            {
                await error.WriteLineAsync("Specify --file PATH and optional --format text|json.");
                return new(2);
            }

            var validation = PluginCatalogConfigurationContract.ValidateFile(file);
            await WriteValidationAsync(validation, file, format, output, error);
            return new(validation.FailureCode);
        }

        await error.WriteLineAsync("Unknown config command. Use 'config --help'.");
        return new(2);
    }

    private static async Task WriteValidationAsync(
        ConfigurationValidation validation,
        string file, string format, TextWriter output, TextWriter error)
    {
        if (format == "json")
        {
            await output.WriteLineAsync(JsonSerializer.Serialize(new
            {
                valid = validation.FailureCode == 0,
                file,
                errors = validation.Errors.Select(issue =>
                    new { code = issue.Code, field = issue.Field, message = issue.Message }),
                warnings = Array.Empty<object>(),
                defaults = (validation.Defaults ?? []).Select(item =>
                    new { field = item.Field, value = item.Value })
            }, new JsonSerializerOptions { WriteIndented = true }));
            return;
        }

        if (validation.FailureCode == 0)
        {
            await output.WriteLineAsync($"Configuration is valid: {file}");
            foreach (var item in validation.Defaults ?? [])
                await output.WriteLineAsync($"Default: {item.Field}={item.Value}");
        }
        else
        {
            foreach (var issue in validation.Errors)
                await error.WriteLineAsync($"{issue.Code} [{issue.Field}]: {issue.Message}");
        }
    }
}
