namespace RustServer.Versions.Api.Cli;

public sealed record ConfigurationValidation(
    int FailureCode,
    IReadOnlyList<ConfigurationIssue> Errors,
    IReadOnlyDictionary<string, string?>? Configuration = null);
