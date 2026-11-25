using Google.Apis.Auth;
using Microsoft.Extensions.Options;
using MomentPath.Application.Authentication;

namespace MomentPath.Infrastructure.Authentication;

/// <summary>
/// Verifies Google ID tokens with Google's own library.
/// </summary>
/// <remarks>
/// <para>
/// <c>GoogleJsonWebSignature.ValidateAsync</c> is used rather than any hand-written JWT parsing.
/// It fetches and caches Google's signing certificates, checks the signature, and validates the
/// issuer and expiry. Writing that by hand is how token-verification vulnerabilities happen, and
/// the approved specification explicitly forbids it.
/// </para>
/// <para>
/// The audience is supplied explicitly. Without it the library accepts a token minted for *any*
/// Google client, which would let an attacker present a token obtained by a completely unrelated
/// app and be accepted here.
/// </para>
/// </remarks>
public sealed class GoogleIdTokenVerifier(IOptions<GoogleAuthOptions> options)
    : IGoogleIdTokenVerifier
{
    private readonly string _clientId = options.Value.ClientId;

    public async Task<VerifiedGoogleIdentity> VerifyAsync(
        string idToken,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(idToken))
        {
            throw new GoogleTokenVerificationException(
                GoogleTokenRejection.Malformed,
                "The ID token was empty.");
        }

        GoogleJsonWebSignature.Payload payload;

        try
        {
            payload = await GoogleJsonWebSignature.ValidateAsync(
                idToken,
                new GoogleJsonWebSignature.ValidationSettings
                {
                    Audience = [_clientId],

                    // No clock-skew tolerance beyond the library default, and no option to skip
                    // signature validation: both exist in the API and both are refused here.
                    HostedDomain = null,
                });
        }
        catch (InvalidJwtException exception)
        {
            throw new GoogleTokenVerificationException(
                ClassifyInvalidJwt(exception),
                "The Google ID token failed validation.",
                exception);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            // Google's certificate endpoint was unreachable. This is an availability problem, not
            // a rejected token, and must not be reported as a credential failure.
            throw new GoogleTokenVerificationException(
                GoogleTokenRejection.VerificationUnavailable,
                "Google's token verification endpoint could not be reached.",
                exception);
        }

        if (string.IsNullOrWhiteSpace(payload.Subject))
        {
            throw new GoogleTokenVerificationException(
                GoogleTokenRejection.MissingSubject,
                "The verified token carried no subject claim.");
        }

        return new VerifiedGoogleIdentity(
            Subject: payload.Subject,
            Email: string.IsNullOrWhiteSpace(payload.Email) ? null : payload.Email,
            DisplayName: FirstNonBlank(payload.Name, payload.GivenName),
            AvatarUrl: string.IsNullOrWhiteSpace(payload.Picture) ? null : payload.Picture);
    }

    /// <summary>
    /// Maps the library's single exception type onto a reason, for logging only.
    /// </summary>
    /// <remarks>
    /// The library reports every failure as <see cref="InvalidJwtException"/> with a message, so
    /// classification is best-effort. It never affects the outcome: every case here is a
    /// rejection, and the client is told the same thing regardless.
    /// </remarks>
    private static GoogleTokenRejection ClassifyInvalidJwt(InvalidJwtException exception)
    {
        var message = exception.Message;

        if (message.Contains("expire", StringComparison.OrdinalIgnoreCase))
        {
            return GoogleTokenRejection.Expired;
        }

        if (message.Contains("audience", StringComparison.OrdinalIgnoreCase))
        {
            return GoogleTokenRejection.WrongAudience;
        }

        if (message.Contains("issuer", StringComparison.OrdinalIgnoreCase))
        {
            return GoogleTokenRejection.WrongIssuer;
        }

        if (message.Contains("signature", StringComparison.OrdinalIgnoreCase))
        {
            return GoogleTokenRejection.InvalidSignature;
        }

        return GoogleTokenRejection.Malformed;
    }

    private static string? FirstNonBlank(params string?[] candidates) =>
        candidates.FirstOrDefault(candidate => !string.IsNullOrWhiteSpace(candidate));
}
