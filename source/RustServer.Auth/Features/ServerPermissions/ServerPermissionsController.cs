using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace RustServer.Auth.Features.ServerPermissions;

[ApiController]
[AllowAnonymous]
[Route("api/internal/server-permissions")]
public sealed class ServerPermissionsController(ServerPermissionsHandler handler) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ServerPermissionsResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ServerPermissionsResponse>> Get(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await handler.HandleAsync(cancellationToken));
    }
}
