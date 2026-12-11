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
    /// <summary>Bytes beginning with the JPEG start-of-image marker.</summary>
    public static byte[] Jpeg(int length = 512)
    {
        var bytes = new byte[length];

        bytes[0] = 0xFF;
        bytes[1] = 0xD8;
        bytes[2] = 0xFF;

        return bytes;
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
