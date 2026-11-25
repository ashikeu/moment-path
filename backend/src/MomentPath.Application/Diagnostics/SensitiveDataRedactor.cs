using System.Diagnostics.CodeAnalysis;

namespace MomentPath.Application.Diagnostics;

/// <summary>
/// Decides whether a named value may be written to a log, and masks it when it may not.
/// <para>
/// The approved specification forbids logging authentication tokens, secrets, private media,
/// unnecessary personal information and exact GPS coordinates. Coordinates matter most here:
/// a log line is the easiest way for an exact home location to escape a system that is
/// otherwise careful about it, and logs are routinely copied into issue trackers and chat.
/// </para>
/// <para>
/// The policy deliberately errs towards over-redaction. Losing a field from a log line costs
/// a little debugging convenience; leaking a coordinate or a refresh token cannot be undone.
/// </para>
/// </summary>
public static class SensitiveDataRedactor
{
    public const string Mask = "[redacted]";

    /// <summary>
    /// Keys that are sensitive in their entirety. Compared after normalisation, so
    /// <c>Latitude</c>, <c>latitude</c> and <c>lat_itude</c> are not needed as separate entries,
    /// but <c>lat</c> and <c>latitude</c> are, because they are distinct words.
    /// </summary>
    private static readonly HashSet<string> ExactKeys = new(StringComparer.Ordinal)
    {
        "lat", "lng", "lon", "latitude", "longitude", "altitude",
        "coord", "coords", "coordinate", "coordinates",
        "geo", "geolocation", "position", "point",
        "email", "mail", "emailaddress",
        "sub", "subject",
        "ip", "ipaddress", "clientip",
        "phone", "phonenumber", "msisdn",
        "address", "homelocation", "homelatitude", "homelongitude",
    };

    /// <summary>
    /// Fragments that make any containing key sensitive. Kept short and unambiguous: broad
    /// fragments such as "auth" would swallow harmless keys like "author".
    /// </summary>
    private static readonly string[] SensitiveFragments =
    [
        "token", "password", "passwd", "secret", "authorization",
        "credential", "apikey", "bearer", "cookie", "signature",
        "privatekey", "connectionstring",
    ];

    /// <summary>
    /// True when a value stored under <paramref name="key"/> must never reach a log sink.
    /// </summary>
    public static bool IsSensitiveKey([NotNullWhen(true)] string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var normalised = Normalise(key);

        if (normalised.Length == 0)
        {
            return false;
        }

        if (ExactKeys.Contains(normalised))
        {
            return true;
        }

        foreach (var fragment in SensitiveFragments)
        {
            if (normalised.Contains(fragment, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <paramref name="value"/> unchanged, or <see cref="Mask"/> when
    /// <paramref name="key"/> is sensitive.
    /// </summary>
    public static string? Redact(string? key, string? value) =>
        IsSensitiveKey(key) ? Mask : value;

    /// <summary>
    /// Masks the sensitive parameters of a query string while leaving the rest readable, so a
    /// log line still shows which request was made.
    /// </summary>
    /// <param name="queryString">
    /// A query string with or without its leading <c>?</c>. Null or empty input is returned
    /// unchanged.
    /// </param>
    public static string? RedactQueryString(string? queryString)
    {
        if (string.IsNullOrEmpty(queryString))
        {
            return queryString;
        }

        var hasLeadingMarker = queryString[0] == '?';
        var body = hasLeadingMarker ? queryString[1..] : queryString;

        if (body.Length == 0)
        {
            return queryString;
        }

        var parts = body.Split('&');

        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            var separator = part.IndexOf('=');

            if (separator <= 0)
            {
                continue;
            }

            var key = part[..separator];

            if (IsSensitiveKey(key))
            {
                parts[i] = string.Concat(key, "=", Mask);
            }
        }

        var rebuilt = string.Join('&', parts);

        return hasLeadingMarker ? string.Concat("?", rebuilt) : rebuilt;
    }

    /// <summary>
    /// Lowercases and strips separators so that <c>X-Access-Token</c>, <c>access_token</c> and
    /// <c>accessToken</c> all normalise to the same comparable form.
    /// </summary>
    private static string Normalise(string key)
    {
        Span<char> buffer = key.Length <= 128 ? stackalloc char[key.Length] : new char[key.Length];
        var written = 0;

        foreach (var character in key)
        {
            if (char.IsLetterOrDigit(character))
            {
                buffer[written++] = char.ToLowerInvariant(character);
            }
        }

        return new string(buffer[..written]);
    }
}
