namespace MomentPath.Domain.Moments;

/// <summary>
/// How a stored photograph must be rotated to be shown the right way up.
/// </summary>
/// <remarks>
/// <para>
/// <strong>This column exists because of M-06, not in spite of it.</strong> Stripping a
/// photograph's metadata removes its EXIF <c>Orientation</c> tag along with everything else, and a
/// phone camera does not rotate its pixels - it writes them in the sensor's order and records a tag
/// saying which way up the phone was. Dropping that tag without replacing it would leave **every
/// portrait photograph in the product displayed on its side**, which is the kind of regression that
/// makes a privacy measure look like a bug and get reverted.
/// </para>
/// <para>
/// So the orientation is read out of the EXIF before the EXIF is destroyed, and kept here. That is
/// strictly better than keeping the tag: the one piece of metadata the product actually needs
/// travels in a typed column that every surface can see and reason about, while the bytes on disk
/// carry no coordinates, no timestamp, no camera serial number and no embedded thumbnail. A kept
/// tag would also mean the file still had an APP1 segment, and "we strip EXIF except for the bit we
/// need" is a sentence that invites the next exception.
/// </para>
/// <para>
/// The numbers are the EXIF values themselves (TIFF tag 0x0112, values 1-8), deliberately, so that
/// this column can be compared against any photograph's original tag without a mapping table that
/// could be wrong in one direction. They are persisted and may never be renumbered.
/// </para>
/// <para>
/// <strong>Only four of the eight are ordinary.</strong> 1, 3, 6 and 8 are the four rotations a
/// phone held in the four obvious ways produces. The other four are mirrored, which a camera
/// produces only with a front-facing "mirror selfie" setting, and are carried faithfully rather
/// than flattened: a mirrored photograph displayed unmirrored is wrong in a way the user can see.
/// </para>
/// </remarks>
public enum MediaOrientation
{
    /// <summary>
    /// No rotation needed, which is also what is recorded when nothing said otherwise.
    /// </summary>
    /// <remarks>
    /// A file with no EXIF, no orientation tag, or a tag outside 1-8 is recorded as this. That is
    /// the same assumption every image decoder makes about a file that says nothing, so it is not
    /// a guess so much as the stated default - and it is the only safe answer, because inventing a
    /// rotation for a file that did not ask for one would turn correct photographs sideways.
    /// </remarks>
    Normal = 1,

    /// <summary>Mirrored left to right.</summary>
    FlipHorizontal = 2,

    /// <summary>Rotated 180 degrees: a phone held upside down.</summary>
    Rotate180 = 3,

    /// <summary>Mirrored top to bottom.</summary>
    FlipVertical = 4,

    /// <summary>Mirrored, then rotated 90 degrees clockwise.</summary>
    Transpose = 5,

    /// <summary>Rotated 90 degrees clockwise: a phone held in portrait, one way.</summary>
    Rotate90 = 6,

    /// <summary>Mirrored, then rotated 90 degrees anticlockwise.</summary>
    Transverse = 7,

    /// <summary>Rotated 90 degrees anticlockwise: a phone held in portrait, the other way.</summary>
    Rotate270 = 8,
}

/// <summary>Helpers for reasoning about an orientation without repeating the eight cases.</summary>
public static class MediaOrientationExtensions
{
    /// <summary>Whether showing these pixels correctly needs the width and height exchanged.</summary>
    /// <remarks>
    /// The four odd orientations - the quarter turns - are the ones that make a 4:3 file a 3:4
    /// picture. Any surface that lays out a thumbnail before the bytes arrive needs this, and
    /// deriving it from the number in eight places is how one of them ends up wrong.
    /// </remarks>
    public static bool SwapsDimensions(this MediaOrientation orientation) => orientation switch
    {
        MediaOrientation.Transpose or MediaOrientation.Rotate90 or
            MediaOrientation.Transverse or MediaOrientation.Rotate270 => true,
        _ => false,
    };

    /// <summary>The clockwise rotation in degrees, ignoring any mirroring.</summary>
    public static int ClockwiseDegrees(this MediaOrientation orientation) => orientation switch
    {
        MediaOrientation.Rotate90 or MediaOrientation.Transpose => 90,
        MediaOrientation.Rotate180 or MediaOrientation.FlipVertical => 180,
        MediaOrientation.Rotate270 or MediaOrientation.Transverse => 270,
        _ => 0,
    };

    /// <summary>Whether the pixels are mirrored as well as rotated.</summary>
    public static bool IsMirrored(this MediaOrientation orientation) => orientation switch
    {
        MediaOrientation.FlipHorizontal or MediaOrientation.FlipVertical or
            MediaOrientation.Transpose or MediaOrientation.Transverse => true,
        _ => false,
    };

    /// <summary>
    /// The orientation an EXIF tag value denotes, or <see cref="MediaOrientation.Normal"/> for
    /// anything outside 1-8.
    /// </summary>
    /// <remarks>
    /// Clamping rather than throwing, because this is fed by a number out of an attacker-controlled
    /// file and "this photograph's orientation tag is 4,000" is not a reason to refuse an upload.
    /// It is a reason to treat the file as saying nothing, which is what a decoder would do.
    /// </remarks>
    public static MediaOrientation FromExifValue(int value) =>
        value is >= 1 and <= 8 ? (MediaOrientation)value : MediaOrientation.Normal;
}
