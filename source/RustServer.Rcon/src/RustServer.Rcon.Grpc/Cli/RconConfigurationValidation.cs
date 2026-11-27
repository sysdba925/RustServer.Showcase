namespace RustServer.Rcon.Grpc.Cli;

public sealed record RconConfigurationValidation(
    int FailureCode,
    IReadOnlyList<RconConfigurationIssue> Errors,
    IReadOnlyDictionary<string, string?>? Configuration = null);
