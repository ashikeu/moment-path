using Microsoft.Extensions.Options;
using MomentPath.Domain.Moments;
using MomentPath.Domain.Privacy;

namespace MomentPath.Application.Privacy;

/// <summary>
/// Refuses to start when the public-location key is unusable (I-38).
/// </summary>
/// <remarks>
/// Data annotations can say the setting is present; only this can say it is a key. Both failures
/// belong at start-up rather than at the first publish, because the first publish is a user making
/// something public and the honest outcomes there are "done" or "refused" - not "stored with no
/// approximated point", which is a row that looks published and has nowhere to be drawn.
/// </remarks>
public sealed class PublicLocationOptionsValidator : IValidateOptions<PublicLocationOptions>
{
    public ValidateOptionsResult Validate(string? name, PublicLocationOptions options)
    {
        byte[] secret;

        try
        {
            secret = options.SecretBytes();
        }
        catch (FormatException)
        {
            // The value is not echoed. A misconfigured secret is still a secret, and a start-up
            // error lands in whatever collects logs.
            return ValidateOptionsResult.Fail(
                $"{PublicLocationOptions.SectionName}:{nameof(PublicLocationOptions.Secret)} " +
                "is not valid base64. Generate one with: openssl rand -base64 32");
        }

        if (secret.Length < PublicLocationProjector.MinimumSecretBytes)
        {
            return ValidateOptionsResult.Fail(
                $"{PublicLocationOptions.SectionName}:{nameof(PublicLocationOptions.Secret)} " +
                $"decodes to {secret.Length} bytes; at least " +
                $"{PublicLocationProjector.MinimumSecretBytes} are required.");
        }

        return ValidateOptionsResult.Success;
    }
}

/// <summary>
/// The one way a place acquires the point Globe may show (A-02, D-72).
/// </summary>
/// <remarks>
/// <para>
/// <strong>It exists so that the key has exactly one reader.</strong> The domain takes the secret
/// as a parameter, which keeps it pure and testable but means any caller could pass any bytes;
/// funnelling every publish through one singleton means there is one place to audit, one place a
/// rotation touches, and no code path that publishes with something other than the configured key.
/// </para>
/// <para>
/// Thin on purpose. The decision about *when* a place publishes belongs to the code that makes a
/// Moment public, and the computation belongs to the domain. This holds the key and nothing else.
/// </para>
/// </remarks>
public sealed class PublicLocationPublisher
{
    private readonly byte[] secret;

    public PublicLocationPublisher(IOptions<PublicLocationOptions> options)
    {
        // Decoded once. The validator has already proved this parses and is long enough, so a
        // failure here is impossible rather than handled - and if that ever stops being true, it
        // should surface at start-up where the validator runs, not at a publish.
        secret = options.Value.SecretBytes();
    }

    /// <summary>
    /// Gives a place its public point if it has none, and reports it either way.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Safe to call on every publish and meant to be: the second Moment made public at a place must
    /// land on the first one's point, and the domain guarantees that by having no way to ask for a
    /// new one.
    /// </para>
    /// <para>
    /// <strong>Nothing ever un-publishes a point.</strong> A user who makes their last public
    /// Moment private again keeps the approximated point on the place, and a later publish reuses
    /// it. Clearing it would mean the next publish computed a *second* offset around the same
    /// truth, and two samples of a disc narrow it to where two discs overlap - so forgetting the
    /// point is the one operation that would reintroduce the averaging this scheme exists to
    /// prevent. The column therefore means "this place has published at least once, ever", which
    /// is weaker than it looks and is the only meaning that is safe.
    /// </para>
    /// <para>
    /// <strong>It is the coordinate to draw, never the decision to draw.</strong> A place holding a
    /// point says nothing about whether anything there is public now. Globe's query is driven by
    /// public Moments and joins to this for the coordinate; a query that started from these columns
    /// would publish places whose Moments had all been made private.
    /// </para>
    /// </remarks>
    public PublicCoordinate Publish(MomentLocation location, DateTimeOffset now) =>
        location.PublishPublicLocation(secret, now);
}
