using System.Buffers.Binary;
using MomentPath.Application.Moments;
using MomentPath.Domain.Moments;

namespace MomentPath.Infrastructure.Media;

/// <summary>
/// Removes every metadata segment from a JPEG, keeping the picture bit-for-bit identical.
/// </summary>
/// <remarks>
/// <para>
/// <strong>This is M-06.</strong> A photograph from a phone camera carries an EXIF block, and that
/// block contains the exact GPS coordinate, the capture timestamp, the device model and often a
/// serial number and an embedded thumbnail. The approved privacy rules say the exact location is
/// never exposed through any public surface and that metadata is stripped before public
/// distribution - and a file is distributed as bytes, so a degraded coordinate in the JSON next to
/// a precise one inside the JPEG protects nobody.
/// </para>
/// <para>
/// <strong>It strips on the way in, not on the way out, and that is the central decision.</strong>
/// Stripping at distribution time would keep the original on disk forever and put a transformation
/// on every public read - which means a cache, a CDN, a thumbnailer or a new endpoint can each
/// serve the unstripped bytes by forgetting to ask. Stripping on ingest means **no stored byte in
/// this product has ever had EXIF in it**, so there is no code path that can leak it, including
/// ones nobody has written yet. What is given up is the owner's own metadata, and that costs
/// nothing here: the capture time, the coordinate, the accuracy and the duration are already
/// columns on the Moment, recorded from the request rather than from a file's headers, so the EXIF
/// was never the product's source for any of them.
/// </para>
/// <para>
/// <strong>Nothing is re-encoded.</strong> A JPEG is a sequence of marker segments wrapped around
/// one block of entropy-coded data; the metadata lives in its own segments, so removing them is a
/// copy that skips some ranges. The compressed image data is copied verbatim, which means no
/// generation loss, no colour shift and no decoder in the pipeline - the last of which matters
/// most, because the alternative is running an image decoder over attacker-controlled bytes.
/// </para>
/// <para>
/// <strong>What is kept, and why each one:</strong>
/// </para>
/// <list type="bullet">
/// <item><description><c>APP0</c> (JFIF): pixel density and a thumbnail-free header. No personal
/// data, and some decoders are happier with it present.</description></item>
/// <item><description><c>APP2</c> <em>when it is an ICC colour profile</em>: a phone camera that
/// tags its output as Display P3 needs that profile to be shown with the right colours, and a
/// profile describes a colour space rather than a person. Any other APP2 is
/// dropped.</description></item>
/// <item><description>Everything that is actually the image: the quantisation and Huffman tables,
/// the frame header, the restart interval and the scans.</description></item>
/// </list>
/// <para>
/// <strong>What is dropped:</strong> APP1 (both EXIF and XMP use it, and XMP carries GPS too),
/// APP2 that is not an ICC profile, APP3 through APP15 (APP13 is Photoshop's IRB, which carries
/// IPTC location and author fields), and every COM comment. **And everything after the end-of-image
/// marker**, which is not part of the picture: appended trailers are where a second copy of the
/// metadata hides, and in a file that arrived over the network they are also where a payload hides.
/// </para>
/// <para>
/// <strong>The orientation is read before it is destroyed</strong> and returned, to be stored as a
/// column (<see cref="MediaOrientation"/>). Without that, stripping would leave every portrait
/// photograph in the product lying on its side.
/// </para>
/// <para>
/// <strong>The file is treated as hostile</strong>, like <see cref="Mp4Duration"/>: every offset is
/// checked against what remains, no length in the file sizes an allocation, the segment walk is a
/// loop rather than recursion, and a file that cannot be parsed is reported as unreadable rather
/// than half-copied. A bounded whole-file buffer is used rather than a seeking stream, because the
/// upload ceiling for a photograph is already enforced before this runs (I-35) and index arithmetic
/// over a span is far easier to verify than pushback over a stream.
/// </para>
/// </remarks>
internal static class JpegMetadata
{
    private const byte Padding = 0xFF;
    private const byte StartOfImage = 0xD8;
    private const byte EndOfImage = 0xD9;
    private const byte StartOfScan = 0xDA;
    private const byte StuffedZero = 0x00;
    private const byte TemporaryMarker = 0x01;
    private const byte FirstRestart = 0xD0;
    private const byte LastRestart = 0xD7;
    private const byte App0 = 0xE0;
    private const byte App1 = 0xE1;
    private const byte App2 = 0xE2;
    private const byte App15 = 0xEF;
    private const byte Comment = 0xFE;

    /// <summary>The EXIF tag number for orientation, in every TIFF-based layout.</summary>
    private const ushort OrientationTag = 0x0112;

    private static readonly byte[] ExifPrefix = "Exif\0\0"u8.ToArray();

    private static readonly byte[] IccProfilePrefix = "ICC_PROFILE\0"u8.ToArray();

    /// <summary>
    /// Writes <paramref name="source"/> to <paramref name="destination"/> without its metadata, and
    /// reports the orientation the metadata claimed.
    /// </summary>
    /// <exception cref="MediaUnreadableException">
    /// The bytes are not a JPEG, or are a JPEG this cannot parse without guessing. Refusing is the
    /// only safe answer: a file we cannot take apart is a file we cannot promise to have stripped,
    /// and storing it would make M-06 a hope rather than a guarantee.
    /// </exception>
    public static MediaOrientation Strip(
        ReadOnlySpan<byte> source,
        Stream destination,
        out long writtenBytes)
    {
        ArgumentNullException.ThrowIfNull(destination);

        if (source.Length < 4 || source[0] != Padding || source[1] != StartOfImage)
        {
            throw new MediaUnreadableException("That photograph was not a JPEG.");
        }

        var orientation = MediaOrientation.Normal;
        var orientationFound = false;
        var written = 0L;

        void Emit(ReadOnlySpan<byte> bytes)
        {
            destination.Write(bytes);
            written += bytes.Length;
        }

        Emit(source[..2]);

        var position = 2;

        while (true)
        {
            // Fill bytes are legal between segments, and a run of them is how some encoders pad.
            // They carry nothing, so they are skipped rather than copied.
            while (position < source.Length && source[position] == Padding &&
                   position + 1 < source.Length && source[position + 1] == Padding)
            {
                position++;
            }

            if (position + 1 >= source.Length)
            {
                // The file ran out before saying the image had ended. Whatever this is, it is not
                // a JPEG we have fully understood, so it is not one we can claim to have stripped.
                throw new MediaUnreadableException("That photograph ended unexpectedly.");
            }

            if (source[position] != Padding)
            {
                throw new MediaUnreadableException("That photograph was not a readable JPEG.");
            }

            var marker = source[position + 1];
            position += 2;

            if (marker == EndOfImage)
            {
                Emit([Padding, EndOfImage]);

                // Deliberately stops here. Anything past the end-of-image marker is not part of
                // the picture, so it is dropped rather than copied - see the remarks.
                break;
            }

            if (marker is TemporaryMarker || (marker >= FirstRestart && marker <= LastRestart))
            {
                // Standalone markers: no length, no payload.
                Emit([Padding, marker]);
                continue;
            }

            if (position + 2 > source.Length)
            {
                throw new MediaUnreadableException("That photograph ended inside a segment.");
            }

            var declaredLength = BinaryPrimitives.ReadUInt16BigEndian(source[position..]);

            // The declared length includes its own two bytes, so anything under two is nonsense
            // and anything over what remains is a file claiming to be longer than it is.
            if (declaredLength < 2 || position + declaredLength > source.Length)
            {
                throw new MediaUnreadableException("That photograph declared a bad segment length.");
            }

            var payload = source.Slice(position + 2, declaredLength - 2);

            if (marker == StartOfScan)
            {
                Emit(source.Slice(position - 2, declaredLength + 2));
                position += declaredLength;

                // The compressed image data follows, with no length to tell us where it ends, so
                // it is scanned for the next real marker. A progressive JPEG has several scans
                // with tables between them, which is why this returns to the loop rather than
                // assuming the next marker ends the file.
                var scanned = CopyEntropyCodedData(source, position, Emit);

                position = scanned;
                continue;
            }

            if (ShouldDrop(marker, payload))
            {
                if (marker == App1 && !orientationFound &&
                    TryReadExifOrientation(payload, out var found))
                {
                    orientation = found;
                    orientationFound = true;
                }

                position += declaredLength;
                continue;
            }

            Emit(source.Slice(position - 2, declaredLength + 2));
            position += declaredLength;
        }

        writtenBytes = written;

        return orientation;
    }

    /// <summary>Whether a marker segment is metadata rather than part of the image.</summary>
    private static bool ShouldDrop(byte marker, ReadOnlySpan<byte> payload)
    {
        if (marker == Comment)
        {
            return true;
        }

        if (marker < App0 || marker > App15)
        {
            // Tables, frame headers, restart intervals: the image itself.
            return false;
        }

        if (marker == App0)
        {
            return false;
        }

        if (marker == App2 && payload.StartsWith(IccProfilePrefix))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Copies the compressed data after a scan header, stopping at the next real marker.
    /// </summary>
    /// <returns>The index of that marker's leading <c>0xFF</c>.</returns>
    /// <remarks>
    /// Inside compressed data a literal <c>0xFF</c> byte is written as <c>FF 00</c>, and restart
    /// markers <c>FF D0</c>-<c>FF D7</c> appear in the middle of it. Both are part of the data and
    /// are copied. Anything else after an <c>0xFF</c> is the end of this scan.
    /// </remarks>
    private static int CopyEntropyCodedData(
        ReadOnlySpan<byte> source,
        int start,
        Action<ReadOnlySpan<byte>> emit)
    {
        var position = start;

        while (position < source.Length)
        {
            if (source[position] != Padding)
            {
                position++;
                continue;
            }

            if (position + 1 >= source.Length)
            {
                break;
            }

            var next = source[position + 1];

            if (next is StuffedZero or Padding || (next >= FirstRestart && next <= LastRestart))
            {
                position += 2;
                continue;
            }

            emit(source[start..position]);

            return position;
        }

        throw new MediaUnreadableException("That photograph ended inside its image data.");
    }

    /// <summary>
    /// Reads the orientation out of an EXIF segment, or returns false if it does not state one.
    /// </summary>
    /// <remarks>
    /// Only IFD0 is read, which is where a camera writes the orientation. The GPS and thumbnail
    /// directories are deliberately never followed: this is about to be deleted, and the less of
    /// an attacker-controlled TIFF tree a parser walks, the better.
    /// </remarks>
    private static bool TryReadExifOrientation(
        ReadOnlySpan<byte> payload,
        out MediaOrientation orientation)
    {
        orientation = MediaOrientation.Normal;

        if (!payload.StartsWith(ExifPrefix))
        {
            // An APP1 that is XMP rather than EXIF. Dropped either way; it just has no tag here.
            return false;
        }

        var tiff = payload[ExifPrefix.Length..];

        if (tiff.Length < 8)
        {
            return false;
        }

        bool bigEndian;

        if (tiff[0] == 0x4D && tiff[1] == 0x4D)
        {
            bigEndian = true;
        }
        else if (tiff[0] == 0x49 && tiff[1] == 0x49)
        {
            bigEndian = false;
        }
        else
        {
            return false;
        }

        if (ReadUInt16(tiff[2..], bigEndian) != 42)
        {
            return false;
        }

        var directoryOffset = ReadUInt32(tiff[4..], bigEndian);

        // Offsets in a TIFF are from the start of its header and are attacker-controlled, so every
        // one is checked against the segment rather than trusted to be sane.
        if (directoryOffset > int.MaxValue || directoryOffset + 2 > (uint)tiff.Length)
        {
            return false;
        }

        var entryCount = ReadUInt16(tiff[(int)directoryOffset..], bigEndian);
        var firstEntry = (int)directoryOffset + 2;

        for (var index = 0; index < entryCount; index++)
        {
            var entry = firstEntry + (index * 12);

            if (entry + 12 > tiff.Length)
            {
                return false;
            }

            var tag = ReadUInt16(tiff[entry..], bigEndian);

            if (tag != OrientationTag)
            {
                continue;
            }

            var type = ReadUInt16(tiff[(entry + 2)..], bigEndian);

            // SHORT and LONG are the only types this tag is ever written as, and both fit in the
            // entry's own four value bytes, so no further offset is followed.
            var value = type switch
            {
                3 => ReadUInt16(tiff[(entry + 8)..], bigEndian),
                4 => (int)ReadUInt32(tiff[(entry + 8)..], bigEndian),
                _ => 0,
            };

            orientation = MediaOrientationExtensions.FromExifValue(value);

            return orientation != MediaOrientation.Normal;
        }

        return false;
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> bytes, bool bigEndian) =>
        bigEndian
            ? BinaryPrimitives.ReadUInt16BigEndian(bytes)
            : BinaryPrimitives.ReadUInt16LittleEndian(bytes);

    private static uint ReadUInt32(ReadOnlySpan<byte> bytes, bool bigEndian) =>
        bigEndian
            ? BinaryPrimitives.ReadUInt32BigEndian(bytes)
            : BinaryPrimitives.ReadUInt32LittleEndian(bytes);
}
