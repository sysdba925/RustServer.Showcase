namespace RustServer.Rcon.Grpc.Cli;

public sealed record RconConfigurationIssue(
    string Code,
    string Field,
    string Message);
