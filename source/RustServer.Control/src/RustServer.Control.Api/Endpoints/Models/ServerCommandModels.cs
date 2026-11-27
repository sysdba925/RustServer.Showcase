/// <summary>
/// RCON command submitted to the development-only server command endpoint.
/// </summary>
/// <param name="Command">Command text to execute.</param>
public sealed record ServerCommandRequest(string? Command);

/// <summary>
/// Result returned by the development-only server command endpoint.
/// </summary>
/// <param name="ResponseMessage">RCON response text, truncated to the endpoint limit when necessary.</param>
public sealed record ServerCommandResponse(string ResponseMessage);
