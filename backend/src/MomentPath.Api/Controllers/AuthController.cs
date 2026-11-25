using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MomentPath.Api.ErrorHandling;
using MomentPath.Application.Authentication;
using MomentPath.Contracts.Authentication;
using MomentPath.Contracts.Common;

namespace MomentPath.Api.Controllers;

/// <summary>
/// Google sign-in and session lifecycle. Google Sign-In is the only authentication method, so
/// there is deliberately no password, registration, forgot-password or reset-password endpoint
/// anywhere in this API.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/auth")]
[EnableRateLimiting(RateLimitPolicies.Authentication)]
public sealed class AuthController(AuthenticationService authentication) : ControllerBase
{
    /// <summary>
    /// Exchanges a verified Google ID token for a Moment Path session.
    /// </summary>
    /// <remarks>
    /// Creates the account on first sign-in. The response is identical in shape either way, with
    /// <c>isNewAccount</c> distinguishing them, so the client does not need a separate
    /// registration call.
    /// </remarks>
    [HttpPost("google")]
    [ProducesResponseType<AuthSessionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> SignInWithGoogle(
        [FromBody] GoogleSignInRequest request,
        CancellationToken cancellationToken)
    {
        var result = await authentication.SignInWithGoogleAsync(
            request.IdToken,
            request.DeviceLabel,
            cancellationToken);

        return result.Succeeded
            ? Ok(ToResponse(result.Session!))
            : Failure(result.FailureReason!.Value);
    }

    /// <summary>
    /// Rotates a refresh token, returning a new session.
    /// </summary>
    /// <remarks>
    /// The presented refresh token is invalidated by this call. Presenting it again is treated as
    /// evidence of capture and revokes every session for that user.
    /// </remarks>
    [HttpPost("refresh")]
    [ProducesResponseType<AuthSessionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh(
        [FromBody] RefreshSessionRequest request,
        CancellationToken cancellationToken)
    {
        var result = await authentication.RefreshAsync(
            request.RefreshToken,
            deviceLabel: null,
            cancellationToken);

        return result.Succeeded
            ? Ok(ToResponse(result.Session!))
            : Failure(result.FailureReason!.Value);
    }

    /// <summary>
    /// Revokes the session the refresh token belongs to.
    /// </summary>
    /// <remarks>
    /// Always returns 204, whether or not the token existed. Reporting the difference would turn
    /// sign-out into an oracle for testing whether a captured refresh token is still valid.
    /// </remarks>
    [HttpPost("signout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> SignOut(
        [FromBody] SignOutRequest request,
        CancellationToken cancellationToken)
    {
        await authentication.SignOutAsync(request.RefreshToken, cancellationToken);

        return NoContent();
    }

    private static AuthSessionResponse ToResponse(IssuedSession session) => new(
        AccessToken: session.AccessToken.Value,
        AccessTokenExpiresAt: session.AccessToken.ExpiresAt,
        RefreshToken: session.RefreshTokenValue,
        RefreshTokenExpiresAt: session.RefreshTokenExpiresAt,
        IsNewAccount: session.IsNewAccount,
        User: new UserProfileResponse(
            session.User.Id,
            session.User.DisplayName,
            session.User.Email,
            session.User.AvatarUrl,
            session.User.CreatedAt));

    /// <summary>
    /// Maps a failure to a status and a stable code.
    /// </summary>
    /// <remarks>
    /// A replayed refresh token is reported as <c>session_revoked</c> rather than as its own
    /// code. That is what actually happened from the client's point of view, and it avoids
    /// telling a caller holding a stolen token that the theft was detected.
    /// </remarks>
    private IActionResult Failure(AuthFailureReason reason)
    {
        var traceId = HttpContext.TraceIdentifier;

        return reason switch
        {
            AuthFailureReason.AccountNotActive => StatusCode(
                StatusCodes.Status403Forbidden,
                ApiErrorResponse.Create(
                    ErrorCodes.Forbidden,
                    "This account cannot sign in.",
                    traceId)),

            AuthFailureReason.SessionExpired => Unauthorized(
                ApiErrorResponse.Create(
                    ErrorCodes.SessionExpired,
                    "The session has expired. Sign in again.",
                    traceId)),

            AuthFailureReason.SessionRevoked or AuthFailureReason.RefreshTokenReplayed => Unauthorized(
                ApiErrorResponse.Create(
                    ErrorCodes.SessionRevoked,
                    "The session is no longer valid. Sign in again.",
                    traceId)),

            _ => Unauthorized(
                ApiErrorResponse.Create(
                    ErrorCodes.Unauthenticated,
                    "Authentication failed.",
                    traceId)),
        };
    }
}
