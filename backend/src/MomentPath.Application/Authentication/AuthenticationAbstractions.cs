using MomentPath.Domain.Users;

namespace MomentPath.Application.Authentication;

/// <summary>
/// The identity claims taken from a Google ID token <em>after</em> its signature, issuer,
/// audience and expiry have been verified.
/// </summary>
/// <param name="Subject">
/// The `sub` claim. This is the identity key. Email is never used for identity, because a Google
/// account's address can change while its subject cannot.
/// </param>
public sealed record VerifiedGoogleIdentity(
    string Subject,
    string? Email,
    string? DisplayName,
    string? AvatarUrl);

/// <summary>
/// Why a Google ID token was rejected. Kept coarse on purpose: the client is told only that
/// authentication failed, while the specific reason goes to the server log.
/// </summary>
public enum GoogleTokenRejection
{
    Malformed,
    InvalidSignature,
    Expired,
    WrongAudience,
    WrongIssuer,
    MissingSubject,
    VerificationUnavailable,
}

public sealed class GoogleTokenVerificationException(
    GoogleTokenRejection reason,
    string message,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    public GoogleTokenRejection Reason { get; } = reason;
}

/// <summary>
/// Verifies Google ID tokens.
/// </summary>
/// <remarks>
/// An interface because the verification itself must never be faked in production code, but
/// tests have to be able to exercise expired, wrong-audience and wrong-issuer paths without
/// minting real Google tokens.
/// </remarks>
public interface IGoogleIdTokenVerifier
{
    /// <summary>
    /// Returns the verified identity, or throws <see cref="GoogleTokenVerificationException"/>.
    /// </summary>
    Task<VerifiedGoogleIdentity> VerifyAsync(string idToken, CancellationToken cancellationToken);
}

/// <summary>A freshly issued access token and its expiry.</summary>
public sealed record AccessToken(string Value, DateTimeOffset ExpiresAt);

/// <summary>
/// A freshly issued refresh token. <see cref="Value"/> leaves the server exactly once; only
/// <see cref="Hash"/> is persisted.
/// </summary>
public sealed record RefreshToken(string Value, byte[] Hash);

public interface ITokenService
{
    AccessToken IssueAccessToken(User user, Guid sessionId);

    RefreshToken IssueRefreshToken();

    /// <summary>Hashes a presented refresh token so it can be looked up by hash.</summary>
    byte[] HashRefreshToken(string refreshTokenValue);

    TimeSpan RefreshTokenLifetime { get; }
}

/// <summary>
/// The persistence operations authentication needs, and nothing more.
/// </summary>
/// <remarks>
/// Narrow on purpose. In particular <see cref="LinkOrGetExistingAsync"/> exists because
/// duplicate-account prevention is a database concern: two concurrent first-time sign-ins for
/// the same Google subject must be resolved by the unique index, not by an application-level
/// check that can race. The implementation translates that constraint violation into the
/// already-existing account.
/// </remarks>
public interface IAuthenticationStore
{
    Task<(User User, ExternalIdentity Identity)?> FindByExternalIdentityAsync(
        ExternalIdentityProvider provider,
        string subject,
        CancellationToken cancellationToken);

    /// <summary>
    /// Creates the user and its external identity, or, if another request won the race, returns
    /// the account that already exists for that subject.
    /// </summary>
    Task<(User User, bool WasCreated)> LinkOrGetExistingAsync(
        User user,
        ExternalIdentity identity,
        CancellationToken cancellationToken);

    Task<UserSession?> FindSessionByRefreshTokenHashAsync(
        byte[] refreshTokenHash,
        CancellationToken cancellationToken);

    Task AddSessionAsync(UserSession session, CancellationToken cancellationToken);

    Task<User?> FindUserByIdAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Revokes every active session for a user. Used when a rotated refresh token is presented
    /// again, which indicates the token was captured.
    /// </summary>
    Task<int> RevokeAllSessionsForUserAsync(
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
