using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MomentPath.Application.Authentication;
using MomentPath.Domain.Users;

namespace MomentPath.Infrastructure.Authentication;

/// <summary>
/// Issues access and refresh tokens.
/// </summary>
/// <remarks>
/// <para>
/// Access tokens are short-lived signed JWTs carrying only what authorization needs: the user
/// id, the session id, and nothing else. No email, no display name, no location. A JWT is
/// readable by anyone holding it, so every claim added is data published to the device and to
/// anything that intercepts it.
/// </para>
/// <para>
/// The session id is included so that a specific session can be identified from an access token
/// without a database lookup, which later phases need for per-device revocation reporting.
/// </para>
/// </remarks>
public sealed class JwtTokenService : ITokenService
{
    /// <summary>Identifies the session an access token was issued for.</summary>
    public const string SessionIdClaimType = "mp_sid";

    /// <summary>
    /// Refresh token entropy. 32 bytes from a cryptographic RNG; guessing is not a realistic
    /// attack, which is why the dangerous case is capture, and why rotation exists.
    /// </summary>
    private const int RefreshTokenBytes = 32;

    private readonly JwtOptions _options;
    private readonly SigningCredentials _signingCredentials;
    private readonly TimeProvider _timeProvider;

    public JwtTokenService(IOptions<JwtOptions> options, TimeProvider timeProvider)
    {
        _options = options.Value;
        _timeProvider = timeProvider;

        var keyBytes = Encoding.UTF8.GetBytes(_options.SigningKey);

        if (keyBytes.Length < JwtOptions.MinimumSigningKeyLength)
        {
            throw new InvalidOperationException(
                $"Jwt:SigningKey must be at least {JwtOptions.MinimumSigningKeyLength} bytes.");
        }

        _signingCredentials = new SigningCredentials(
            new SymmetricSecurityKey(keyBytes),
            SecurityAlgorithms.HmacSha256);
    }

    public TimeSpan RefreshTokenLifetime => _options.RefreshTokenLifetime;

    public AccessToken IssueAccessToken(User user, Guid sessionId)
    {
        var now = _timeProvider.GetUtcNow();
        var expiresAt = now.Add(_options.AccessTokenLifetime);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = _signingCredentials,
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = user.Id.ToString(),
                [SessionIdClaimType] = sessionId.ToString(),
                [JwtRegisteredClaimNames.Jti] = Guid.CreateVersion7().ToString(),
            },
        };

        var handler = new JsonWebTokenHandler();

        return new AccessToken(handler.CreateToken(descriptor), expiresAt);
    }

    public RefreshToken IssueRefreshToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(RefreshTokenBytes);

        // Base64url so the value is safe in JSON, headers and logs-that-should-not-have-it alike.
        var value = Base64UrlEncoder.Encode(bytes);

        return new RefreshToken(value, HashRefreshToken(value));
    }

    public byte[] HashRefreshToken(string refreshTokenValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshTokenValue);

        // A plain SHA-256, not a password hash. The input is 256 bits of random data, so there is
        // no dictionary to attack and nothing for a slow KDF to defend against; the hash exists
        // so that a database disclosure yields no usable tokens.
        return SHA256.HashData(Encoding.UTF8.GetBytes(refreshTokenValue));
    }

    /// <summary>
    /// Reads the user and session identifiers from a validated principal.
    /// </summary>
    /// <remarks>
    /// Only ever called on a principal the authentication middleware has already validated, so
    /// this parses rather than trusts: a malformed claim yields null instead of an exception.
    /// </remarks>
    public static (Guid UserId, Guid SessionId)? ReadIdentity(ClaimsPrincipal principal)
    {
        var subject = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;

        var sessionId = principal.FindFirst(SessionIdClaimType)?.Value;

        if (!Guid.TryParse(subject, out var userId) || !Guid.TryParse(sessionId, out var parsedSession))
        {
            return null;
        }

        return (userId, parsedSession);
    }
}
