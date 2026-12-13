using System.ComponentModel.DataAnnotations;
using MomentPath.Domain.Privacy;

namespace MomentPath.Application.Privacy;

/// <summary>
/// Where the key that approximates public coordinates comes from (A-02, D-72, I-38).
/// </summary>
/// <remarks>
/// <para>
/// <strong>A secret, and a more consequential one than the signing key.</strong> A stolen signing
/// key forges sessions until it is rotated and the damage stops there; this key turns every point
/// the product has ever published back into the real one, retroactively and permanently, because
/// the published points are already out in the world and the stored ones never move. Supplied by
/// user-secrets in development and by an environment variable elsewhere, never committed, and the
/// application refuses to start without it.
/// </para>
/// <para>
/// <strong>It must not be stored where the points it protects are stored.</strong> Nothing in code
/// can enforce that - a connection string and a key can both be read from the same environment -
/// so it is written here, in the file the next person configuring this will read: a backup of the
/// database that also contains this key is a backup of everybody's exact locations.
/// </para>
/// <para>
/// <strong>Rotation changes new publications only.</strong> Every point already published came from
/// the key in force at the time and must keep its value, or tiles, clusters and caches disagree and
/// the before-and-after pair of points for one place narrows the truth to where two discs overlap.
/// So rotating is not a migration: it changes what the next place to publish gets, and
/// <c>MomentLocation.PublicLocationPublishedAt</c> is the record of which key era a given point
/// belongs to. Nothing here versions the key, because nothing yet needs to re-derive an old point;
/// when something does, that date is what it will have to work from.
/// </para>
/// </remarks>
public sealed class PublicLocationOptions
{
    public const string SectionName = "PublicLocation";

    /// <summary>
    /// The key, base64-encoded, decoding to at least
    /// <see cref="PublicLocationProjector.MinimumSecretBytes"/> bytes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Base64 rather than the plain string the signing key uses, and the difference is
    /// deliberate.</strong> A free-text setting invites a passphrase, and a memorable passphrase
    /// carries perhaps forty bits of entropy however many characters it runs to - which is
    /// searchable, and this is the one key where a successful search yields real people's homes.
    /// Requiring base64 makes thirty-two random bytes the obvious thing to supply, because it is
    /// the only thing convenient to supply: <c>openssl rand -base64 32</c>.
    /// </para>
    /// <para>
    /// The length rule is written on the decoded bytes rather than on this string, because that is
    /// what the projector keys. A <c>MinLength</c> here would count base64 characters, which is a
    /// different number, and the one case it would wave through - a long string that decodes to
    /// almost nothing - is exactly the one worth catching.
    /// </para>
    /// </remarks>
    [Required(AllowEmptyStrings = false)]
    public string Secret { get; init; } = string.Empty;

    /// <summary>The decoded key.</summary>
    /// <exception cref="FormatException">If the value is not base64.</exception>
    public byte[] SecretBytes() => Convert.FromBase64String(Secret);

    /// <summary>
    /// Never renders the key, whatever is holding it.
    /// </summary>
    /// <remarks>
    /// Options objects reach logs by accident - a structured log that captures a scope, a
    /// diagnostic page that dumps configuration, an exception message that interpolates the thing
    /// it failed on. S-07 says coordinates and secrets are never logged, and the cheapest way to
    /// keep that true of this one is for the object to have nothing to render.
    /// </remarks>
    public override string ToString() => $"{nameof(PublicLocationOptions)} {{ Secret = <redacted> }}";
}
