using System.Buffers.Binary;

namespace MomentPath.Infrastructure.UnitTests.Media;

/// <summary>
/// Builds the few bytes of an MP4 that state how long it is.
/// </summary>
/// <remarks>
/// Not a video: an <c>ftyp</c> box and a <c>moov</c> containing an <c>mvhd</c>, which is all the
/// duration reader looks at. Building them here rather than committing a sample file is what makes
/// the awkward cases testable - a timescale of zero, a box that claims to end past the end of the
/// file, a 64-bit length - none of which any real encoder produces and all of which an attacker
/// can.
/// </remarks>
internal static class Mp4Builder
{
    /// <summary>A file whose movie header states <paramref name="ticks"/> at a given timescale.</summary>
    public static byte[] WithDuration(uint timescale, uint ticks) =>
        Concat(Ftyp(), Box("moov", MovieHeaderVersion0(timescale, ticks)));

    /// <summary>The same, in the 64-bit form a long recording uses.</summary>
    public static byte[] WithDuration64(uint timescale, ulong ticks) =>
        Concat(Ftyp(), Box("moov", MovieHeaderVersion1(timescale, ticks)));

    public static byte[] Ftyp()
    {
        // "isom" plus one compatible brand: the shape every MP4 starts with.
        var payload = Concat("isom"u8.ToArray(), [0, 0, 2, 0], "isomiso2mp41"u8.ToArray());

        return Box("ftyp", payload);
    }

    /// <summary>A box, its length and type written the way the format specifies.</summary>
    public static byte[] Box(string type, byte[] payload)
    {
        var box = new byte[8 + payload.Length];

        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        WriteType(box.AsSpan(4), type);
        payload.CopyTo(box, 8);

        return box;
    }

    /// <summary>A box whose declared length is a lie, for the reader to refuse.</summary>
    public static byte[] BoxWithDeclaredSize(string type, byte[] payload, uint declaredSize)
    {
        var box = Box(type, payload);

        BinaryPrimitives.WriteUInt32BigEndian(box, declaredSize);

        return box;
    }

    /// <summary>A box using the 64-bit length form, which a large file legitimately does.</summary>
    public static byte[] BoxWithExtendedSize(string type, byte[] payload)
    {
        var box = new byte[16 + payload.Length];

        BinaryPrimitives.WriteUInt32BigEndian(box, 1);
        WriteType(box.AsSpan(4), type);
        BinaryPrimitives.WriteUInt64BigEndian(box.AsSpan(8), (ulong)box.Length);
        payload.CopyTo(box, 16);

        return box;
    }

    public static byte[] MovieHeaderVersion0(uint timescale, uint ticks)
    {
        var payload = new byte[100];

        // Version 0, then three flag bytes left at zero.
        payload[0] = 0;

        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(4), 0);  // creation time
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(8), 0);  // modification time
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(12), timescale);
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(16), ticks);

        return Box("mvhd", payload);
    }

    public static byte[] MovieHeaderVersion1(uint timescale, ulong ticks)
    {
        var payload = new byte[112];

        payload[0] = 1;

        BinaryPrimitives.WriteUInt64BigEndian(payload.AsSpan(4), 0);   // creation time
        BinaryPrimitives.WriteUInt64BigEndian(payload.AsSpan(12), 0);  // modification time
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(20), timescale);
        BinaryPrimitives.WriteUInt64BigEndian(payload.AsSpan(24), ticks);

        return Box("mvhd", payload);
    }

    /// <summary>
    /// A byte run standing in for the coordinate a phone camera writes into its user-data box.
    /// </summary>
    /// <remarks>
    /// Android writes a <c>&#169;xyz</c> atom holding the real latitude and longitude. This is that
    /// shape: tests assert the run is absent afterwards, which proves the box's contents were
    /// overwritten rather than merely unreferenced.
    /// </remarks>
    public static readonly byte[] PrivateMarker = "\u00a9xyz+23.8103+090.4125/"u8.ToArray();

    /// <summary>A user-data box carrying the location atom, as a camera writes it.</summary>
    public static byte[] UserData() => Box("udta", PrivateMarker);

    /// <summary>The metadata tree, which is where XMP and the device name usually sit.</summary>
    public static byte[] Metadata() =>
        Box("meta", Concat([0, 0, 0, 0], Box("ilst", PrivateMarker)));

    /// <summary>An extension box, which writers use for XMP and vendor blobs.</summary>
    public static byte[] ExtensionBox() => Box("uuid", PrivateMarker);

    /// <summary>
    /// Media data whose compressed bytes happen to spell a box header.
    /// </summary>
    /// <remarks>
    /// Not contrived: four given bytes occur in any large enough run of compressed video, and the
    /// consequence of walking into <c>mdat</c> as though it were a box tree is overwriting frames
    /// with zeroes. This is the one file in these tests that must come out unchanged.
    /// </remarks>
    public static byte[] MediaDataThatLooksLikeBoxes() =>
        Box("mdat", Concat(Box("udta", PrivateMarker), Box("meta", PrivateMarker)));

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

    private static void WriteType(Span<byte> destination, string type)
    {
        for (var i = 0; i < 4; i++)
        {
            destination[i] = (byte)type[i];
        }
    }
}
