namespace MomentPath.Domain.Common;

/// <summary>
/// The rule for a device-generated identifier, in one place.
/// </summary>
/// <remarks>
/// <para>
/// Every offline-first write in this product is addressed by an identifier the device generated
/// before it had a network connection - a journey, a fix, a gap, and now a Moment. They all
/// appear in URLs and in unique indexes, so the character set is restricted rather than trusted:
/// letters, digits, hyphen and underscore cover a GUID in any format and nothing else.
/// </para>
/// <para>
/// It lives here because the tracking tier and the Moment tier both need exactly this rule, and a
/// rule written twice eventually disagrees with itself - the same reason
/// <see cref="Moments.MomentLimits"/> exists.
/// </para>
/// </remarks>
public static class ClientIdentifier
{
    /// <summary>
    /// The longest a device-generated identifier may be.
    /// </summary>
    /// <remarks>
    /// 64 characters: a GUID is 36 with hyphens, so this leaves room for a prefix without leaving
    /// room for a client to push an unbounded string into an indexed column.
    /// </remarks>
    public const int MaxLength = 64;

    /// <summary>
    /// Trims and validates an identifier, naming the thing it identifies in any failure.
    /// </summary>
    /// <param name="value">The identifier as the client sent it.</param>
    /// <param name="what">
    /// What it identifies - "journey", "point", "moment" - used only to make the message say
    /// which one was wrong when a device sends a batch of several kinds.
    /// </param>
    public static string Normalise(string? value, string what)
    {
        var trimmed = (value ?? string.Empty).Trim();

        if (trimmed.Length == 0)
        {
            throw new DomainException($"A client {what} identifier is required.");
        }

        if (trimmed.Length > MaxLength)
        {
            throw new DomainException(
                $"A client {what} identifier may not exceed {MaxLength} characters.");
        }

        foreach (var character in trimmed)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '-' && character != '_')
            {
                throw new DomainException(
                    $"A client {what} identifier may contain only letters, digits, hyphens and " +
                    "underscores.");
            }
        }

        return trimmed;
    }
}
