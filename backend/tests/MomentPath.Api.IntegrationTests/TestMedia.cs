namespace MomentPath.Api.IntegrationTests;

/// <summary>
/// The smallest files that are genuinely the format they claim to be.
/// </summary>
/// <remarks>
/// The server checks that uploaded bytes begin the way their declared format must begin, and reads
/// a video's length out of its own container, so a test cannot upload a buffer of zeroes and call
/// it a photo. These builders produce the least file that passes those checks, which is the point:
/// the test is about the endpoint, and a real JPEG from a camera would hide which byte mattered.
/// </remarks>
internal static class TestMedia
{
    /// <summary>
    /// A complete JPEG of a given length, carrying no metadata.
    /// </summary>
    /// <remarks>
    /// Three bytes and a signature used to be enough, because that was all the server read. It is
    /// not enough now: the server takes every photograph apart to strip its metadata (M-06) and
    /// refuses one it cannot parse, so a buffer of zeroes with a JPEG signature on the front is
    /// rejected - correctly. The padding is zeroes rather than anything, because an <c>0xFF</c>
    /// inside compressed data would be read as a marker.
    /// </remarks>
    public static byte[] Jpeg(int length = 512)
    {
        var head = new List<byte>([0xFF, 0xD8]);

        head.AddRange(Segment(0xDA, [0x01, 0x01, 0x00, 0x00, 0x3F, 0x00]));

        var padding = Math.Max(0, length - head.Count - 2);

        return [.. head, .. new byte[padding], 0xFF, 0xD9];
    }

    /// <summary>
    /// A JPEG carrying an EXIF block: an orientation tag, and a coordinate to go looking for.
    /// </summary>
    /// <remarks>
    /// What a phone camera actually uploads. The tests that matter most use this one: that the
    /// private bytes do not survive to the download, and that the orientation does survive, in the
    /// response rather than in the file.
    /// </remarks>
    public static byte[] JpegWithExif(int orientation = 6)
    {
        var tiff = new List<byte>(
        [
            0x49, 0x49,              // "II" - little-endian
            0x2A, 0x00,              // 42
            0x08, 0x00, 0x00, 0x00,  // IFD0 begins immediately after this header
            0x02, 0x00,              // two entries
        ]);

        // The orientation tag, type SHORT, one value, held in the entry's own value field.
        tiff.AddRange([0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00]);
        tiff.AddRange([(byte)orientation, 0x00, 0x00, 0x00]);

        // A second entry whose value sits in the data area after the directory - which is where a
        // real camera puts the GPS sub-directory and the embedded thumbnail.
        var dataOffset = 8 + 2 + (2 * 12) + 4;

        tiff.AddRange([0x0F, 0x01, 0x02, 0x00]);
        tiff.AddRange(BitConverter.GetBytes((uint)PrivateMarker.Length));
        tiff.AddRange(BitConverter.GetBytes((uint)dataOffset));
        tiff.AddRange([0x00, 0x00, 0x00, 0x00]);  // no further directory
        tiff.AddRange(PrivateMarker);

        var app1 = new List<byte>("Exif\0\0"u8.ToArray());

        app1.AddRange(tiff);

        var head = new List<byte>([0xFF, 0xD8]);

        head.AddRange(Segment(0xE1, [.. app1]));
        head.AddRange(Segment(0xDA, [0x01, 0x01, 0x00, 0x00, 0x3F, 0x00]));

        return [.. head, .. new byte[64], 0xFF, 0xD9];
    }

    /// <summary>
    /// The byte run standing in for what a camera writes into its EXIF.
    /// </summary>
    /// <remarks>
    /// A stand-in for the coordinate, the serial number and the embedded thumbnail at once: a test
    /// that downloads a stored photograph and cannot find this sequence has shown that none of the
    /// segment survived, which is stronger than checking that one named tag was cleared.
    /// </remarks>
    public static readonly byte[] PrivateMarker = "LAT23.8103-LON90.4125-SERIAL"u8.ToArray();

    private static byte[] Segment(byte marker, byte[] payload)
    {
        var segment = new byte[4 + payload.Length];

        segment[0] = 0xFF;
        segment[1] = marker;
        segment[2] = (byte)((payload.Length + 2) >> 8);
        segment[3] = (byte)(payload.Length + 2);
        payload.CopyTo(segment, 4);

        return segment;
    }

    /// <summary>An MP4 whose movie header states the given length.</summary>
    public static byte[] Mp4(double seconds)
    {
        const uint Timescale = 1_000;

        var ticks = (uint)Math.Round(seconds * Timescale);

        return [.. Ftyp(), .. Box("moov", MovieHeader(Timescale, ticks))];
    }

    /// <summary>Bytes that are a PNG, for sending under a content type they are not.</summary>
    public static byte[] Png(int length = 64)
    {
        var bytes = new byte[length];

        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

        signature.CopyTo(bytes);

        return bytes;
    }

    private static byte[] Ftyp() =>
        Box("ftyp", [.. "isom"u8, 0, 0, 2, 0, .. "isomiso2avc1mp41"u8]);

    /// <summary>A version 0 movie header: timescale at offset 12, duration at 16.</summary>
    private static byte[] MovieHeader(uint timescale, uint ticks)
    {
        var payload = new byte[100];

        WriteUInt32(payload, 12, timescale);
        WriteUInt32(payload, 16, ticks);

        return Box("mvhd", payload);
    }

    private static byte[] Box(string type, ReadOnlySpan<byte> payload)
    {
        var box = new byte[8 + payload.Length];

        WriteUInt32(box, 0, (uint)box.Length);

        for (var i = 0; i < 4; i++)
        {
            box[4 + i] = (byte)type[i];
        }

        payload.CopyTo(box.AsSpan(8));

        return box;
    }

    private static void WriteUInt32(byte[] target, int offset, uint value)
    {
        target[offset] = (byte)(value >> 24);
        target[offset + 1] = (byte)(value >> 16);
        target[offset + 2] = (byte)(value >> 8);
        target[offset + 3] = (byte)value;
    }
}
