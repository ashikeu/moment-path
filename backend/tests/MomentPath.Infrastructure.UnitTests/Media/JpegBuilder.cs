using System.Buffers.Binary;

namespace MomentPath.Infrastructure.UnitTests.Media;

/// <summary>
/// Builds JPEGs segment by segment, including the ones no encoder would produce.
/// </summary>
/// <remarks>
/// Not a picture: a structurally valid marker sequence whose payloads are recognisable filler. That
/// is exactly what the stripper reads - it never decodes an image - and building the files here
/// rather than committing samples is what makes the interesting cases reachable: EXIF written
/// big-endian, an orientation tag of 97, a segment that claims to be longer than the file, a
/// trailer glued on after the end-of-image marker.
/// </remarks>
internal static class JpegBuilder
{
    /// <summary>A byte run that stands in for the private data a camera writes into its EXIF.</summary>
    /// <remarks>
    /// Tests assert this sequence does not appear anywhere in the output. It is a stand-in for the
    /// GPS coordinate, the serial number and the embedded thumbnail at once: if a single byte of
    /// the segment survived, this would be found.
    /// </remarks>
    public static readonly byte[] PrivateMarker = "LAT23.8103-LON90.4125-SERIAL"u8.ToArray();

    public static byte[] Soi() => [0xFF, 0xD8];

    public static byte[] Eoi() => [0xFF, 0xD9];

    /// <summary>A marker segment with a correctly computed length.</summary>
    public static byte[] Segment(byte marker, byte[] payload)
    {
        var segment = new byte[4 + payload.Length];

        segment[0] = 0xFF;
        segment[1] = marker;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort)(payload.Length + 2));
        payload.CopyTo(segment, 4);

        return segment;
    }

    /// <summary>A segment whose declared length is a lie, for the parser to refuse.</summary>
    public static byte[] SegmentWithDeclaredLength(byte marker, byte[] payload, ushort declared)
    {
        var segment = Segment(marker, payload);

        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), declared);

        return segment;
    }

    /// <summary>A JFIF header: the one APP segment that is kept.</summary>
    public static byte[] Jfif() =>
        Segment(0xE0, Concat("JFIF\0"u8.ToArray(), [0x01, 0x02, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00]));

    /// <summary>An ICC colour profile in APP2, which is kept because it describes colour, not a person.</summary>
    public static byte[] IccProfile() =>
        Segment(0xE2, Concat("ICC_PROFILE\0"u8.ToArray(), [0x01, 0x01], Filler(40, 0x5A)));

    /// <summary>An APP2 that is not an ICC profile, which is dropped like any other APP segment.</summary>
    public static byte[] OtherApp2() =>
        Segment(0xE2, Concat("MPF\0"u8.ToArray(), PrivateMarker));

    /// <summary>A comment segment.</summary>
    public static byte[] Comment(string text) =>
        Segment(0xFE, System.Text.Encoding.ASCII.GetBytes(text));

    /// <summary>Photoshop's APP13 block, which carries IPTC location and author fields.</summary>
    public static byte[] PhotoshopIrb() =>
        Segment(0xED, Concat("Photoshop 3.0\0"u8.ToArray(), PrivateMarker));

    /// <summary>XMP in APP1, which is not EXIF but does carry a coordinate.</summary>
    public static byte[] Xmp() =>
        Segment(
            0xE1,
            Concat(
                "http://ns.adobe.com/xap/1.0/\0"u8.ToArray(),
                "<x:xmpmeta>"u8.ToArray(),
                PrivateMarker,
                "</x:xmpmeta>"u8.ToArray()));

    /// <summary>
    /// An EXIF segment in APP1, stating an orientation and carrying private data after it.
    /// </summary>
    /// <param name="orientationValue">
    /// The raw tag value, so a test can write 97 and check the stripper treats nonsense as silence.
    /// </param>
    /// <param name="bigEndian">
    /// Whether the TIFF block is written "MM" rather than "II". Real cameras write both.
    /// </param>
    /// <param name="includeTag">False to build an EXIF block with no orientation tag at all.</param>
    public static byte[] Exif(int orientationValue, bool bigEndian = false, bool includeTag = true)
    {
        var entries = new List<byte[]>();

        if (includeTag)
        {
            // A SHORT value lives in the first two bytes of the entry's four-byte value field, so
            // where those two bytes sit depends on the byte order the file declared. Getting this
            // wrong is how an orientation reader silently returns zero for half of all cameras.
            var packed = bigEndian ? (uint)orientationValue << 16 : (uint)orientationValue;

            entries.Add(Entry(0x0112, 3, 1, packed, bigEndian));
        }

        // A second entry whose value sits in the data area after the directory, which is where a
        // real GPS sub-directory and a thumbnail live.
        var dataOffset = (uint)(8 + 2 + ((entries.Count + 1) * 12) + 4);

        entries.Add(Entry(0x010F, 2, (uint)PrivateMarker.Length, dataOffset, bigEndian));

        var tiff = new List<byte[]>
        {
            bigEndian ? [0x4D, 0x4D] : [0x49, 0x49],
            Number16(42, bigEndian),
            Number32(8, bigEndian),
            Number16((ushort)entries.Count, bigEndian),
        };

        tiff.AddRange(entries);
        tiff.Add(Number32(0, bigEndian));
        tiff.Add(PrivateMarker);

        var payload = new List<byte[]> { "Exif\0\0"u8.ToArray() };

        payload.AddRange(tiff);

        return Segment(0xE1, Concat([.. payload]));
    }

    /// <summary>
    /// A scan: its header, then compressed data, then the end-of-image marker.
    /// </summary>
    /// <remarks>
    /// The data deliberately contains a stuffed <c>FF 00</c> and a restart marker, because both
    /// look like the start of a segment to anything that is not reading the format properly - and
    /// a stripper that stopped at either would truncate the picture.
    /// </remarks>
    public static byte[] ScanWithData() =>
        Concat(
            Segment(0xDA, [0x01, 0x01, 0x00, 0x00, 0x3F, 0x00]),
            [0x12, 0x34, 0xFF, 0x00, 0x56, 0xFF, 0xD0, 0x78, 0x9A, 0xFF, 0x00, 0xBC]);

    /// <summary>The image tables a real file carries between its metadata and its scan.</summary>
    public static byte[] Tables() =>
        Concat(
            Segment(0xDB, Concat([0x00], Filler(64, 0x10))),   // quantisation table
            Segment(0xC0, [0x08, 0x00, 0x40, 0x00, 0x40, 0x01, 0x01, 0x11, 0x00]), // frame header
            Segment(0xC4, Concat([0x00], Filler(28, 0x01))));  // Huffman table

    /// <summary>
    /// A structurally complete JPEG of a chosen total length, carrying no metadata.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For tests about the store rather than about the stripper: they care how many bytes were
    /// written and where, so they need a file of a given size that survives stripping unchanged.
    /// Carrying no metadata is what makes it survive unchanged - which is itself the useful
    /// property, because it means those tests measure the store and not the stripper.
    /// </para>
    /// <para>
    /// The padding is zeroes, which is legal inside compressed data. Anything containing an
    /// <c>0xFF</c> would be read as a marker and change where the file appears to end.
    /// </para>
    /// </remarks>
    public static byte[] Whole(int totalLength, byte[]? metadata = null)
    {
        var head = Concat(
            Soi(),
            metadata ?? [],
            Segment(0xDA, [0x01, 0x01, 0x00, 0x00, 0x3F, 0x00]));

        var padding = Math.Max(0, totalLength - head.Length - 2);

        return Concat(head, Filler(padding, 0x00), Eoi());
    }

    public static byte[] Filler(int length, byte value)
    {
        var bytes = new byte[length];

        Array.Fill(bytes, value);

        return bytes;
    }

    public static byte[] Concat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(part => part.Length)];
        var offset = 0;

        foreach (var part in parts)
        {
            part.CopyTo(result, offset);
            offset += part.Length;
        }

        return result;
    }

    private static byte[] Entry(ushort tag, ushort type, uint count, uint value, bool bigEndian) =>
        Concat(
            Number16(tag, bigEndian),
            Number16(type, bigEndian),
            Number32(count, bigEndian),
            Number32(value, bigEndian));

    private static byte[] Number16(ushort value, bool bigEndian)
    {
        var bytes = new byte[2];

        if (bigEndian)
        {
            BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        }
        else
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        }

        return bytes;
    }

    private static byte[] Number32(uint value, bool bigEndian)
    {
        var bytes = new byte[4];

        if (bigEndian)
        {
            BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        }
        else
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        }

        return bytes;
    }
}
