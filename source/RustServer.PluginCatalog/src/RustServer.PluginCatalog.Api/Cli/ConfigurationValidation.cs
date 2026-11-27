namespace RustServer.PluginCatalog.Api.Cli;

public sealed record ConfigurationValidation(
    int FailureCode,
    IReadOnlyList<ConfigurationIssue> Errors,
    IReadOnlyDictionary<string, string?>? Configuration = null,
    IReadOnlyList<ConfigurationDefault>? Defaults = null);
