using System.Reflection;
using System.Text.Json;
using RustServer.Auth.Cli;

namespace RustServer.Auth.Launcher.Cli;

public sealed record AuthCommandResult(
    int? ExitCode,
    IReadOnlyDictionary<string, string?>? Configuration = null);

/// <summary>
/// Routes CLI commands without initializing the ASP.NET Core web host.
/// </summary>
public static class AuthCommandDispatcher
{
    public static async Task<AuthCommandResult> DispatchAsync(
        string[] args,
        TextWriter? output = null,
        TextWriter? error = null)
    {
        output ??= Console.Out;
        error ??= Console.Error;

        if (args.Length == 0)
        {
            await error.WriteLineAsync("A command is required. Use --help.");
            return new AuthCommandResult(2);
        }

        if (IsSingleArgument(args, "--help") || IsSingleArgument(args, "-h"))
        {
            await output.WriteLineAsync(
                """
                Usage:
                  RustServer.Auth.Launcher --config PATH
                  RustServer.Auth.Launcher config <command> [options]
                  RustServer.Auth.Launcher --version
                  RustServer.Auth.Launcher --help

                Commands:
                  config validate    Validate an existing ENV configuration file
                  config schema      Display the Auth configuration schema

                Options:
                  --config PATH      Validate an ENV file and start Auth
                  --help             Display help without starting services
                  --version          Display the installed Launcher version

                Examples:
                  RustServer.Auth.Launcher config schema --format json
                  RustServer.Auth.Launcher config validate --file /path/to/auth.env --format json
                  RustServer.Auth.Launcher --config /path/to/auth.env

                RUSTSERVER_AUTH_URL is supplied by the runtime environment.
                """);

            return new AuthCommandResult(0);
        }

        if (IsSingleArgument(args, "--version"))
        {
            Assembly assembly = typeof(AuthCommandDispatcher).Assembly;
            string version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion
                ?? assembly.GetName().Version?.ToString()
                ?? "unknown";

            await output.WriteLineAsync($"RustServer.Auth {version}");
            return new AuthCommandResult(0);
        }

        if (args[0] == "config")
        {
            return await HandleConfigAsync(args[1..], output, error);
        }

        if (args.Length == 2 && args[0] == "--config" &&
            !string.IsNullOrWhiteSpace(args[1]))
        {
            ConfigurationValidation validation = AuthConfigurationContract.ValidateFile(args[1]);

            if (validation.ExitCode != 0)
            {
                await WriteValidationAsync(validation, args[1], "text", output, error);
                return new AuthCommandResult(validation.ExitCode);
            }

            return new AuthCommandResult(null, validation.Values);
        }

        await error.WriteLineAsync("Unknown or incomplete command. Use --help.");
        return new AuthCommandResult(2);
    }

    private static async Task<AuthCommandResult> HandleConfigAsync(
        string[] args,
        TextWriter output,
        TextWriter error)
    {
        if (args.Length == 0 || IsSingleArgument(args, "--help"))
        {
            await output.WriteLineAsync(
                """
                Usage: RustServer.Auth.Launcher config <command> [options]

                Commands:
                  validate    Validate an ENV file without starting the server
                  schema      Display the application-owned configuration schema

                Use 'config validate --help' or 'config schema --help' for details.
                """);

            return new AuthCommandResult(0);
        }

        if (args[0] == "validate")
        {
            return await HandleValidateAsync(args[1..], output, error);
        }

        if (args[0] == "schema")
        {
            return await HandleSchemaAsync(args[1..], output, error);
        }

        await error.WriteLineAsync("Unknown config command. Use 'config --help'.");
        return new AuthCommandResult(2);
    }

    private static async Task<AuthCommandResult> HandleSchemaAsync(
        string[] args,
        TextWriter output,
        TextWriter error)
    {
        if (IsSingleArgument(args, "--help"))
        {
            await output.WriteLineAsync(
                """
                Usage: RustServer.Auth.Launcher config schema [--format json]

                Options:
                  --format json    Output the application-owned schema as JSON
                  --help           Display command help
                """);

            return new AuthCommandResult(0);
        }

        bool supported = args.Length == 0 ||
            (args.Length == 2 && args[0] == "--format" && args[1] == "json");

        if (!supported)
        {
            await error.WriteLineAsync("Invalid schema arguments. Use 'config schema --help'.");
            return new AuthCommandResult(2);
        }

        try
        {
            await output.WriteLineAsync(AuthConfigurationContract.GetSchemaJson());
            return new AuthCommandResult(0);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await error.WriteLineAsync("The packaged Auth configuration schema is unavailable.");
            return new AuthCommandResult(2);
        }
    }

    private static async Task<AuthCommandResult> HandleValidateAsync(
        string[] args,
        TextWriter output,
        TextWriter error)
    {
        if (IsSingleArgument(args, "--help"))
        {
            await output.WriteLineAsync(
                """
                Usage: RustServer.Auth.Launcher config validate --file PATH [--format FORMAT]

                Options:
                  --file PATH       Required ENV configuration file
                  --format FORMAT   text (default) or json
                  --help            Display command help

                The caller must supply the same RUSTSERVER_AUTH_URL as the runtime.
                """);

            return new AuthCommandResult(0);
        }

        string? path = null;
        string format = "text";
        bool hasFormat = false;

        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];

            if (argument == "--file" && path is null && index + 1 < args.Length)
            {
                path = args[++index];
            }
            else if (argument == "--format" && !hasFormat && index + 1 < args.Length)
            {
                format = args[++index];
                hasFormat = true;
            }
            else
            {
                await error.WriteLineAsync("Invalid validation arguments. Use 'config validate --help'.");
                return new AuthCommandResult(2);
            }
        }

        if (string.IsNullOrWhiteSpace(path) || (format != "text" && format != "json"))
        {
            await error.WriteLineAsync("Invalid --file or --format argument. Use 'config validate --help'.");
            return new AuthCommandResult(2);
        }

        ConfigurationValidation validation = AuthConfigurationContract.ValidateFile(path);
        await WriteValidationAsync(validation, path, format, output, error);

        return new AuthCommandResult(validation.ExitCode);
    }

    private static async Task WriteValidationAsync(
        ConfigurationValidation validation,
        string path,
        string format,
        TextWriter output,
        TextWriter error)
    {
        IReadOnlyList<ConfigurationIssue> warnings =
            validation.Warnings ?? Array.Empty<ConfigurationIssue>();
        IReadOnlyList<ConfigurationDefault> defaults =
            validation.Defaults ?? Array.Empty<ConfigurationDefault>();

        if (format == "json")
        {
            string result = JsonSerializer.Serialize(new
            {
                valid = validation.ExitCode == 0,
                file = path,
                errors = validation.Errors.Select(issue => new
                {
                    code = issue.Code,
                    field = issue.Field,
                    message = issue.Message
                }),
                warnings = warnings.Select(issue => new
                {
                    code = issue.Code,
                    field = issue.Field,
                    message = issue.Message
                }),
                defaults = defaults.Select(selected => new
                {
                    field = selected.Field,
                    value = selected.Value
                })
            }, new JsonSerializerOptions
            {
                WriteIndented = true
            });

            await output.WriteLineAsync(result);
            return;
        }

        foreach (ConfigurationIssue issue in validation.Errors)
        {
            await error.WriteLineAsync($"{issue.Code} [{issue.Field}]: {issue.Message}");
        }

        foreach (ConfigurationIssue warning in warnings)
        {
            await error.WriteLineAsync($"{warning.Code} [{warning.Field}]: {warning.Message}");
        }

        if (validation.ExitCode == 0)
        {
            await output.WriteLineAsync($"Configuration is valid: {path}");

            foreach (ConfigurationDefault selected in defaults)
            {
                await output.WriteLineAsync($"Default {selected.Field} = {selected.Value}");
            }
        }
    }

    private static bool IsSingleArgument(string[] args, string value)
    {
        return args.Length == 1 && args[0] == value;
    }
}
