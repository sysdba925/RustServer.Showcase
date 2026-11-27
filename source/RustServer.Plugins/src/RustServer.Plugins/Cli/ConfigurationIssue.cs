namespace RustServer.Plugins.Cli;

public sealed record ConfigurationIssue(string Code, string Field, string Message);
