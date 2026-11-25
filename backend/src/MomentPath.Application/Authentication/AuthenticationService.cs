using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MomentPath.Domain.Users;

namespace MomentPath.Application.Authentication;

public enum AuthFailureReason
{
    InvalidGoogleToken,
    AccountNotActive,
    InvalidRefreshToken,
    SessionExpired,
    SessionRevoked,

    /// <summary>
    /// A refresh token that had already been rotated was presented again. This is evidence the
    /// token was captured, not an ordinary error.
    /// </summary>
    RefreshTokenReplayed,
}

public sealed record IssuedSession(
    User User,
    Guid SessionId,
    AccessToken AccessToken,
    string RefreshTokenValue,
    DateTimeOffset RefreshTokenExpiresAt,
    bool IsNewAccount);

public sealed class AuthenticationResult
{
    private AuthenticationResult(IssuedSession? session, AuthFailureReason? failureReason)
    {
        Session = session;
        FailureReason = failureReason;
    }

    public IssuedSession? Session { get; }

    public AuthFailureReason? FailureReason { get; }

    public bool Succeeded => Session is not null;

    public static AuthenticationResult Success(IssuedSession session) => new(session, null);

    public static AuthenticationResult Failure(AuthFailureReason reason) => new(null, reason);
}

/// <summary>
/// Google sign-in and application session lifecycle.
/// </summary>
/// <remarks>
/// The security model, in short: a Google ID token proves who the user is exactly once, at
/// exchange time, and is then discarded. Everything afterwards uses a session this backend
/// issued and can revoke. The refresh token rotates on every use and is stored only as a hash,
/// so a database disclosure yields nothing usable and a captured token is detectable.
/// </remarks>
public sealed class AuthenticationService(
    IGoogleIdTokenVerifier googleIdTokenVerifier,
    ITokenService tokenService,
    IAuthenticationStore store,
    TimeProvider timeProvider,
    IOptions<JwtOptions> jwtOptions,
    ILogger<AuthenticationService> logger)
{
    private readonly JwtOptions _jwt = jwtOptions.Value;

    public async Task<AuthenticationResult> SignInWithGoogleAsync(
        string idToken,
        string? deviceLabel,
        CancellationToken cancellationToken)
    {
        VerifiedGoogleIdentity identity;

        try
        {
            identity = await googleIdTokenVerifier.VerifyAsync(idToken, cancellationToken);
        }
        catch (GoogleTokenVerificationException exception)
        {
            // The specific reason is useful to us and useless-to-dangerous to the caller, so it
            // goes to the log and the client is told only that authentication failed.
            logger.LogWarning(
                "Google ID token rejected: {Reason}.",
                exception.Reason);

            return AuthenticationResult.Failure(AuthFailureReason.InvalidGoogleToken);
        }

        var now = timeProvider.GetUtcNow();

        var existing = await store.FindByExternalIdentityAsync(
            ExternalIdentityProvider.Google,
            identity.Subject,
            cancellationToken);

        User user;
        var isNewAccount = false;

        if (existing is { } found)
        {
            user = found.User;

            if (!user.CanAuthenticate)
            {
                logger.LogWarning(
                    "Sign-in refused for user {UserId}: status {Status}.",
                    user.Id,
                    user.Status);

                return AuthenticationResult.Failure(AuthFailureReason.AccountNotActive);
            }

            // Google owns the display name, email and avatar, so refresh them on every sign-in.
            // Identity itself is untouched.
            user.UpdateProfileFromProvider(
                identity.DisplayName ?? user.DisplayName,
                identity.Email,
                identity.AvatarUrl);

            user.RecordSeen(now);
            found.Identity.RecordAuthentication(now);
        }
        else
        {
            var newUser = User.Create(
                identity.DisplayName ?? identity.Email ?? "Moment Path user",
                identity.Email,
                identity.AvatarUrl,
                now);

            var newIdentity = ExternalIdentity.Create(
                newUser.Id,
                ExternalIdentityProvider.Google,
                identity.Subject,
                now);

            // Resolved by the unique index on (Provider, Subject) rather than by a prior check,
            // so two concurrent first sign-ins cannot create two accounts.
            var linked = await store.LinkOrGetExistingAsync(
                newUser,
                newIdentity,
                cancellationToken);

            user = linked.User;
            isNewAccount = linked.WasCreated;

            if (!user.CanAuthenticate)
            {
                return AuthenticationResult.Failure(AuthFailureReason.AccountNotActive);
            }

            if (isNewAccount)
            {
                logger.LogInformation("Created account {UserId} from Google sign-in.", user.Id);
            }
        }

        var session = await IssueSessionAsync(user, deviceLabel, now, isNewAccount, cancellationToken);

        await store.SaveChangesAsync(cancellationToken);

        return AuthenticationResult.Success(session);
    }

    public async Task<AuthenticationResult> RefreshAsync(
        string refreshTokenValue,
        string? deviceLabel,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var hash = tokenService.HashRefreshToken(refreshTokenValue);

        var session = await store.FindSessionByRefreshTokenHashAsync(hash, cancellationToken);

        if (session is null)
        {
            return AuthenticationResult.Failure(AuthFailureReason.InvalidRefreshToken);
        }

        if (session.ReplacedBySessionId is not null)
        {
            // The token was already rotated, so whoever is presenting it now is replaying a
            // captured value. The legitimate client holds the newer token. Revoking the whole
            // family is the only safe response: we cannot tell attacker from victim here.
            var revoked = await store.RevokeAllSessionsForUserAsync(
                session.UserId,
                now,
                cancellationToken);

            await store.SaveChangesAsync(cancellationToken);

            logger.LogWarning(
                "Rotated refresh token replayed for user {UserId}. Revoked {Count} session(s).",
                session.UserId,
                revoked);

            return AuthenticationResult.Failure(AuthFailureReason.RefreshTokenReplayed);
        }

        if (session.RevokedAt is not null)
        {
            return AuthenticationResult.Failure(AuthFailureReason.SessionRevoked);
        }

        if (!session.IsActiveAt(now))
        {
            return AuthenticationResult.Failure(AuthFailureReason.SessionExpired);
        }

        var user = await store.FindUserByIdAsync(session.UserId, cancellationToken);

        if (user is null || !user.CanAuthenticate)
        {
            return AuthenticationResult.Failure(AuthFailureReason.AccountNotActive);
        }

        user.RecordSeen(now);

        var replacement = await IssueSessionAsync(
            user,
            deviceLabel ?? session.DeviceLabel,
            now,
            isNewAccount: false,
            cancellationToken);

        session.MarkReplacedBy(replacement.SessionId, now);

        await store.SaveChangesAsync(cancellationToken);

        return AuthenticationResult.Success(replacement);
    }

    /// <summary>
    /// Revokes the session a refresh token belongs to.
    /// </summary>
    /// <remarks>
    /// Deliberately idempotent and silent about whether the token existed: sign-out must not
    /// become an oracle for probing which refresh tokens are valid.
    /// </remarks>
    public async Task SignOutAsync(string refreshTokenValue, CancellationToken cancellationToken)
    {
        var hash = tokenService.HashRefreshToken(refreshTokenValue);
        var session = await store.FindSessionByRefreshTokenHashAsync(hash, cancellationToken);

        if (session is null)
        {
            return;
        }

        session.Revoke(timeProvider.GetUtcNow());

        await store.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Session revoked by sign-out for user {UserId}.", session.UserId);
    }

    private async Task<IssuedSession> IssueSessionAsync(
        User user,
        string? deviceLabel,
        DateTimeOffset now,
        bool isNewAccount,
        CancellationToken cancellationToken)
    {
        var refreshToken = tokenService.IssueRefreshToken();

        var session = UserSession.Issue(
            user.Id,
            refreshToken.Hash,
            deviceLabel,
            now,
            tokenService.RefreshTokenLifetime);

        await store.AddSessionAsync(session, cancellationToken);

        var accessToken = tokenService.IssueAccessToken(user, session.Id);

        return new IssuedSession(
            user,
            session.Id,
            accessToken,
            refreshToken.Value,
            session.ExpiresAt,
            isNewAccount);
    }

    /// <summary>Exposed so the API can report access-token lifetime without re-reading config.</summary>
    public TimeSpan AccessTokenLifetime => _jwt.AccessTokenLifetime;
}
