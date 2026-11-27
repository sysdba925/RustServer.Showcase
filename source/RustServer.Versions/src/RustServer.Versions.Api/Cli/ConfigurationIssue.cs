namespace RustServer.Versions.Api.Cli;

public sealed record ConfigurationIssue(string Code, string Field, string Message);
