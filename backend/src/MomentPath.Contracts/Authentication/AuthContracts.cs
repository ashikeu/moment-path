using System.ComponentModel.DataAnnotations;

namespace MomentPath.Contracts.Authentication;

/// <summary>
/// Exchanges a Google ID token for a Moment Path session.
/// </summary>
/// <remarks>
/// The ID token is the <em>only</em> identity input. The client deliberately does not send a
/// subject, email, display name or avatar: every one of those is read from the token after the
/// server has verified its signature. Trusting client-supplied profile fields would let any
/// caller claim to be any account.
/// </remarks>
public sealed class GoogleSignInRequest
{
    [Required(AllowEmptyStrings = false)]
    [StringLength(4096, MinimumLength = 16)]
    public string IdToken { get; init; } = string.Empty;

    /// <summary>
    /// Optional human-readable device name, shown in session management. Never an identifier,
    /// and never used for authorization.
    /// </summary>
    [StringLength(120)]
    public string? DeviceLabel { get; init; }
}

public sealed class RefreshSessionRequest
{
    [Required(AllowEmptyStrings = false)]
    [StringLength(512, MinimumLength = 16)]
    public string RefreshToken { get; init; } = string.Empty;
}

public sealed class SignOutRequest
{
    [Required(AllowEmptyStrings = false)]
    [StringLength(512, MinimumLength = 16)]
    public string RefreshToken { get; init; } = string.Empty;
}

/// <summary>
/// A user's own profile. Returned only to the authenticated owner.
/// </summary>
public sealed record UserProfileResponse(
    Guid Id,
    string DisplayName,
    string? Email,
    string? AvatarUrl,
    DateTimeOffset CreatedAt);

/// <summary>
/// An issued session.
/// </summary>
/// <remarks>
/// <paramref name="RefreshToken"/> is returned exactly once, at issue time, and the server keeps
/// only its SHA-256 hash. If the client loses it, the user signs in again; it cannot be
/// recovered from the server.
/// </remarks>
public sealed record AuthSessionResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt,
    bool IsNewAccount,
    UserProfileResponse User);
