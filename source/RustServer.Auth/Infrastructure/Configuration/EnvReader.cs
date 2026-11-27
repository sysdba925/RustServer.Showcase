using RustServer.Auth.Cli;

namespace RustServer.Auth.Infrastructure.Configuration;

/// <summary>
/// Loads the optional local development ENV file through the same parser
/// used by the installed Launcher, without changing process environment.
/// </summary>
public static class EnvReader
{
    public static IReadOnlyDictionary<string, string?>? Load()
    {
        string path = Path.Combine(AppContext.BaseDirectory, ".env");

        if (!File.Exists(path))
        {
            path = Path.Combine(Directory.GetCurrentDirectory(), ".env");
        }

        if (!File.Exists(path))
        {
            return null;
        }

        ConfigurationValidation result = AuthConfigurationContract.ParseDevelopmentFile(path);

        if (result.ExitCode != 0)
        {
            string details = string.Join("; ", result.Errors.Select(error =>
                $"{error.Code} [{error.Field}]: {error.Message}"));

            throw new InvalidOperationException(
                $"Local ENV configuration is invalid: {details}");
        }

        return result.Values
            ?? throw new InvalidOperationException("Valid ENV configuration has no values.");
    }
}
