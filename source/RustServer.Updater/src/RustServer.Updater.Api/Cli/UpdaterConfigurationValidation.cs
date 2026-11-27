namespace RustServer.Updater.Api.Cli;

public sealed record UpdaterConfigurationIssue(
    string Code,
    string Field,
    string Message);

public sealed record UpdaterConfigurationDefault(
    string Field,
    string Value);

public sealed record UpdaterConfigurationValidation(
    int ExitCode,
    IReadOnlyList<UpdaterConfigurationIssue> Errors,
    IReadOnlyList<UpdaterConfigurationDefault>? Defaults = null,
    IReadOnlyDictionary<string, string?>? Configuration = null);
