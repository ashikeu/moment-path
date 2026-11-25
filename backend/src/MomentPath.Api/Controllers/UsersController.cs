using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MomentPath.Application.Authentication;
using MomentPath.Contracts.Authentication;
using MomentPath.Contracts.Common;
using MomentPath.Infrastructure.Authentication;

namespace MomentPath.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/users")]
[Authorize]
public sealed class UsersController(IAuthenticationStore store) : ControllerBase
{
    /// <summary>
    /// The signed-in user's own profile.
    /// </summary>
    /// <remarks>
    /// The user identifier comes from the validated access token, never from a route or query
    /// parameter. There is deliberately no endpoint for fetching an arbitrary user by id: when
    /// other users' profiles become visible in Phase 9, that will be a separate contract with
    /// relationship checks, not this one with an id parameter bolted on.
    /// </remarks>
    [HttpGet("me")]
    [ProducesResponseType<UserProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetCurrentUser(CancellationToken cancellationToken)
    {
        var identity = JwtTokenService.ReadIdentity(User);

        if (identity is null)
        {
            // The token validated but its claims are not what we issue. Treat as unauthenticated
            // rather than crashing on a parse.
            return Unauthorized(ApiErrorResponse.Create(
                ErrorCodes.Unauthenticated,
                "The access token is missing required claims.",
                HttpContext.TraceIdentifier));
        }

        var user = await store.FindUserByIdAsync(identity.Value.UserId, cancellationToken);

        if (user is null)
        {
            // A valid token for an account that no longer exists: the account was deleted while
            // the token was still within its short lifetime.
            return Unauthorized(ApiErrorResponse.Create(
                ErrorCodes.SessionRevoked,
                "The account for this session no longer exists.",
                HttpContext.TraceIdentifier));
        }

        return Ok(new UserProfileResponse(
            user.Id,
            user.DisplayName,
            user.Email,
            user.AvatarUrl,
            user.CreatedAt));
    }
}
