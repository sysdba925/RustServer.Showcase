using RustServer.Control.Application.Servers;

namespace RustServer.Control.Api.Endpoints;

public static class ServerCommandEndpoints
{
    public static RouteGroupBuilder MapServerCommandEndpoints(this RouteGroupBuilder server, bool includeCommand)
    {
        if (includeCommand)
        {
            server.MapPost("/command", ExecuteServerCommandAsync)
                .WithName("ExecuteServerCommand");
        }

        return server;
    }

    private static async Task<IResult> ExecuteServerCommandAsync(
        ServerCommandRequest? request,
        IRconClient commandClient,
        CancellationToken cancellationToken)
    {
        const int maximumCommandLength = 4_096;
        const int maximumResponseLength = 16_384;

        if (string.IsNullOrWhiteSpace(request?.Command))
        {
            return Results.ValidationProblem(
                new Dictionary<string, string[]>
                {
                    ["command"] = ["A non-empty command is required."]
                });
        }

        if (request.Command.Length > maximumCommandLength)
        {
            return Results.ValidationProblem(
                new Dictionary<string, string[]>
                {
                    ["command"] = [$"Command length must not exceed {maximumCommandLength} characters."]
                });
        }

        try
        {
            var result = await commandClient.ExecuteCommandAsync(request.Command, cancellationToken);
            var responseMessage = result.ResponseMessage.Length <= maximumResponseLength
                ? result.ResponseMessage
                : result.ResponseMessage[..maximumResponseLength];

            return Results.Ok(new ServerCommandResponse(responseMessage));
        }
        catch (RconClientConfigurationException)
        {
            return Results.Problem(
                title: "Rust server RCON is not configured",
                detail: "Rust server RCON configuration is incomplete or invalid.",
                statusCode: StatusCodes.Status500InternalServerError);
        }
        catch (RconClientException)
        {
            return Results.Problem(
                title: "Rust server command failed",
                detail: "Unable to execute the Rust server command.",
                statusCode: StatusCodes.Status502BadGateway);
        }
    }
}
