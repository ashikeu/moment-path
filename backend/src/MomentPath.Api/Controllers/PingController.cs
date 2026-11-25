using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using MomentPath.Contracts.Diagnostics;

namespace MomentPath.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/ping")]
public sealed class PingController(IHostEnvironment environment) : ControllerBase
{
    /// <summary>
    /// Confirms that the API is reachable and that request routing, versioning and JSON
    /// serialisation all work. Requires no authentication, because it has to be callable from
    /// the diagnostics screen before sign-in exists.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<PingResponse>(StatusCodes.Status200OK)]
    public ActionResult<PingResponse> Get()
    {
        var response = new PingResponse(
            Service: "moment-path-api",
            ApiVersion: "1.0",
            Environment: environment.EnvironmentName,
            ServerTime: DateTimeOffset.UtcNow);

        return Ok(response);
    }
}
