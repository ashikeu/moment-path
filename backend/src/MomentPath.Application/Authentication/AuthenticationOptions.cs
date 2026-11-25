using System.ComponentModel.DataAnnotations;

namespace MomentPath.Application.Authentication;

/// <summary>Google OAuth configuration.</summary>
public sealed class GoogleAuthOptions
{
    public const string SectionName = "GoogleAuth";

    /// <summary>
    /// The OAuth <em>web</em> client ID. The Android app passes it as `serverClientId` so that
    /// Google issues an ID token addressed to this backend, and the backend requires it as the
    /// token's `aud`. A client ID is public by design and is not a secret.
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    public string ClientId { get; init; } = string.Empty;
}

/// <summary>Application session configuration.</summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    /// <summary>
    /// Minimum signing key length. HS256 keys shorter than the 256-bit hash output weaken the
    /// MAC, and the JWT library refuses them anyway.
    /// </summary>
    public const int MinimumSigningKeyLength = 32;

    [Required(AllowEmptyStrings = false)]
    public string Issuer { get; init; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    public string Audience { get; init; } = string.Empty;

    /// <summary>
    /// Symmetric signing key. **A secret.** Supplied by user-secrets in development and by an
    /// environment variable elsewhere; it is never committed, and the application refuses to
    /// start without it.
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    [MinLength(MinimumSigningKeyLength)]
    public string SigningKey { get; init; } = string.Empty;

    /// <summary>
    /// Short by design. A stolen access token stays useful only for this long, and the refresh
    /// token, which is revocable, carries the long-lived part of the session.
    /// </summary>
    [Range(1, 1440)]
    public int AccessTokenMinutes { get; init; } = 15;

    [Range(1, 365)]
    public int RefreshTokenDays { get; init; } = 30;

    public TimeSpan AccessTokenLifetime => TimeSpan.FromMinutes(AccessTokenMinutes);

    public TimeSpan RefreshTokenLifetime => TimeSpan.FromDays(RefreshTokenDays);
}
