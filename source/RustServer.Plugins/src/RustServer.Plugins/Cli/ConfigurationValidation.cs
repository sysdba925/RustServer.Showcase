namespace RustServer.Plugins.Cli;

public sealed record ConfigurationValidation(
    int FailureCode,
    IReadOnlyList<ConfigurationIssue> Errors,
    IReadOnlyDictionary<string, string?>? Configuration = null,
    IReadOnlyDictionary<string, string>? Defaults = null);
