namespace MomentPath.Domain.Moments;

/// <summary>
/// The media formats a Moment may carry, and the file extension each one is stored under.
/// </summary>
/// <remarks>
/// <para>
/// <strong>A whitelist of two, and the shortness is the point.</strong> Every byte of media in
/// this product comes from the app's own camera (M-01, D-50), and that camera produces JPEG
/// photographs and MP4 video. Anything else arriving at the upload endpoint did not come from a
/// capture, so there is nothing to gain by accepting it and a file type to defend by not.
/// </para>
/// <para>
/// The extension is chosen here rather than taken from the request, because it ends up as a real
/// name on a real filesystem (D-53). A client-supplied extension is how a path becomes an
/// executable, and no amount of sanitising a client string is as strong as never using one.
/// </para>
/// <para>
/// This maps a declared content type to a kind. It does <em>not</em> verify that the bytes match
/// the declaration - that is a check on the content itself and belongs with the code that has the
/// bytes in its hands.
/// </para>
/// </remarks>
public static class MomentMediaFormat
{
    public const string JpegContentType = "image/jpeg";

    public const string Mp4ContentType = "video/mp4";

    /// <summary>
    /// Resolves a declared content type to the kind of media it is and the extension it is stored
    /// under, or returns false for anything not on the whitelist.
    /// </summary>
    /// <remarks>
    /// The comparison ignores case and any parameters after a semicolon, because
    /// <c>image/jpeg; charset=binary</c> is the same declaration dressed differently and a client
    /// that sends it is not attacking anything.
    /// </remarks>
    public static bool TryResolve(
        string? contentType,
        out MomentMediaKind kind,
        out string extension)
    {
        var declared = Canonicalise(contentType);

        switch (declared)
        {
            case JpegContentType:
                kind = MomentMediaKind.Photo;
                extension = "jpg";
                return true;

            case Mp4ContentType:
                kind = MomentMediaKind.Video;
                extension = "mp4";
                return true;

            default:
                kind = default;
                extension = string.Empty;
                return false;
        }
    }

    /// <summary>The canonical content type for a kind, used when writing an asset's metadata.</summary>
    public static string ContentTypeFor(MomentMediaKind kind) => kind switch
    {
        MomentMediaKind.Photo => JpegContentType,
        MomentMediaKind.Video => Mp4ContentType,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown media kind."),
    };

    /// <summary>The extension a kind is stored under, without a leading dot.</summary>
    public static string ExtensionFor(MomentMediaKind kind) => kind switch
    {
        MomentMediaKind.Photo => "jpg",
        MomentMediaKind.Video => "mp4",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown media kind."),
    };

    /// <summary>Whether a content type is accepted at all.</summary>
    public static bool IsAccepted(string? contentType) =>
        TryResolve(contentType, out _, out _);

    private static string Canonicalise(string? contentType)
    {
        var value = (contentType ?? string.Empty).Trim();
        var separator = value.IndexOf(';');

        if (separator >= 0)
        {
            value = value[..separator].TrimEnd();
        }

        return value.ToLowerInvariant();
    }
}
