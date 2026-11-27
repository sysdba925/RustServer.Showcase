using RustServer.Control.Application.Servers;
using RustServer.Control.Domain.Servers;
using RustServer.Control.Infrastructure.Servers;

namespace RustServer.Control.Api.Endpoints;

public static class ServerConfigurationEndpoints
{
    public static RouteGroupBuilder MapServerConfigurationEndpoints(this RouteGroupBuilder server)
    {
        server.MapGet("/configuration", (IServerConfigurationStore configurationStore) =>
            ExecuteConfigurationRead(configurationStore))
            .WithName("GetServerConfiguration")
            .WithSummary("Gets desired configuration and the configuration effective for the current Rust process.")
            .Produces<ServerConfigurationResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        server.MapPut("/configuration", (
            UpdateServerConfigurationRequest request,
            IServerConfigurationStore configurationStore) =>
            ExecuteConfigurationUpdate(request, configurationStore))
            .WithName("UpdateServerConfiguration")
            .WithSummary("Updates Control's desired game-server configuration without restarting Rust.")
            .Produces<ServerConfigurationResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        return server;
    }

    private static IResult ExecuteConfigurationRead(IServerConfigurationStore configurationStore)
    {
        try
        {
            return Results.Ok(ServerConfigurationResponse.From(configurationStore.Get()));
        }
        catch (ServerConfigurationStoreException)
        {
            return Results.Problem(
                title: "Server configuration is unavailable",
                detail: "Control-owned server configuration could not be read.",
                statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private static IResult ExecuteConfigurationUpdate(
        UpdateServerConfigurationRequest request,
        IServerConfigurationStore configurationStore)
    {
        if (!TryCreateServerConfiguration(request, out var configuration, out var errors))
        {
            return Results.ValidationProblem(errors);
        }

        try
        {
            configurationStore.SetDesired(configuration);
            return Results.Ok(ServerConfigurationResponse.From(configurationStore.Get()));
        }
        catch (ServerConfigurationStoreException)
        {
            return Results.Problem(
                title: "Server configuration is unavailable",
                detail: "Control-owned server configuration could not be saved.",
                statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private static bool TryCreateServerConfiguration(
        UpdateServerConfigurationRequest request,
        out ServerConfiguration configuration,
        out Dictionary<string, string[]> errors)
    {
        ArgumentNullException.ThrowIfNull(request);

        errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(request.Hostname))
        {
            errors["hostname"] = ["Hostname is required."];
        }
        else if (request.Hostname.Length > 200)
        {
            errors["hostname"] = ["Hostname must not exceed 200 characters."];
        }

        if (request.Description is null)
        {
            errors["description"] = ["Description is required and may be empty."];
        }
        else if (request.Description.Length > 2_000)
        {
            errors["description"] = ["Description must not exceed 2000 characters."];
        }

        if (request.MaxPlayers is < 1 or > 10_000)
        {
            errors["maxPlayers"] = ["MaxPlayers must be between 1 and 10000."];
        }

        if (request.TickRate is < 1 or > 128)
        {
            errors["tickRate"] = ["TickRate must be between 1 and 128."];
        }

        if (request.SaveInterval is < 1 or > 86_400)
        {
            errors["saveInterval"] = ["SaveInterval must be between 1 and 86400 seconds."];
        }

        if (request.Seed is < 0)
        {
            errors["seed"] = ["Seed must be between 0 and 2147483647."];
        }

        if (request.WorldSize is < 1_000 or > 6_000)
        {
            errors["worldSize"] = ["WorldSize must be between 1000 and 6000."];
        }

        if (errors.Count > 0)
        {
            configuration = null!;
            return false;
        }

        configuration = new ServerConfiguration(
            request.Hostname,
            request.Description!,
            request.MaxPlayers,
            request.TickRate,
            request.SaveInterval,
            request.Seed,
            request.WorldSize);
        return true;
    }
}
