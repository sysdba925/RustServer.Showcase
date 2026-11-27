public sealed record SnapshotsConfigurationIssue(
    string Code,
    string Field,
    string Message);

public sealed record SnapshotsConfigurationDefault(
    string Field,
    string Value);

public sealed record SnapshotsConfigurationValidation(
    int FailureCode,
    IReadOnlyList<SnapshotsConfigurationIssue> Errors,
    IReadOnlyList<SnapshotsConfigurationDefault>? Defaults = null,
    IReadOnlyDictionary<string, string?>? Configuration = null);
