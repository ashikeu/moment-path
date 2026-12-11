using System.Buffers.Binary;

namespace MomentPath.Infrastructure.Media;

/// <summary>
/// Reads how long an MP4 runs, from the file itself.
/// </summary>
/// <remarks>
/// <para>
/// <strong>This exists so that M-03 is a server-side limit.</strong> A duration taken from the
/// request body is a client-side limit with a server-shaped hole in it, and the hole is the one
/// that stores a ten-minute video as "15 seconds" (D-60). An MP4 states its own duration, so the
/// server can measure the file it has just received.
/// </para>
/// <para>
/// It needs no transcoder and no dependency. An MP4 is a tree of boxes, each one a length and a
/// four-character type; the duration lives in <c>moov/mvhd</c> as a timescale (ticks per second)
/// and a tick count. This walks the top level for <c>moov</c>, then <c>moov</c> for <c>mvhd</c>,
/// and reads those two numbers. Nothing else in the file is examined and no media is decoded.
/// </para>
/// <para>
/// <strong>Everything here treats the file as hostile.</strong> It is attacker-controlled input
/// being parsed by a hand-written parser, which is the classic shape of a bad afternoon. So: no
/// recursion beyond the one level it needs, a bound on how many boxes it will look at, every
/// length checked against what remains of the file, and no allocation that a field in the file
/// can size. A file it cannot make sense of is reported as unreadable rather than guessed at.
/// </para>
/// </remarks>
internal static class Mp4Duration
{
    /// <summary>
    /// How many sibling boxes it will walk before giving up.
    /// </summary>
    /// <remarks>
    /// `moov` is normally the first or second box in a file and `mvhd` is required to be the first
    /// inside it. A file that puts them past this many siblings is either not an MP4 or is trying
    /// to make a parser work hard.
    /// </remarks>
    private const int MaxBoxesScanned = 256;

    /// <summary>The largest `mvhd` worth reading. The real one is 100 or 112 bytes.</summary>
    private const int MaxHeaderBytes = 512;

    private const uint Moov = 0x6D6F_6F76; // "moov"
    private const uint Mvhd = 0x6D76_6864; // "mvhd"

    /// <summary>
    /// Reads the duration, or returns false if the file does not state one intelligibly.
    /// </summary>
    /// <remarks>
    /// False rather than an exception, because "this is not a readable MP4" is an ordinary thing
    /// for an upload to be and the caller has a specific answer for it. The stream must be
    /// seekable, which it is: the bytes have already been written to disk by the time this runs.
    /// </remarks>
    public static bool TryRead(Stream stream, out TimeSpan duration)
    {
        duration = default;

        if (!stream.CanSeek)
        {
            return false;
        }

        try
        {
            stream.Position = 0;

            if (!TryFindBox(stream, Moov, stream.Length, out var moovStart, out var moovLength))
            {
                return false;
            }

            stream.Position = moovStart;

            if (!TryFindBox(stream, Mvhd, moovStart + moovLength, out var mvhdStart, out var mvhdLength))
            {
                return false;
            }

            stream.Position = mvhdStart;

            return TryReadMovieHeader(stream, mvhdLength, out duration);
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Walks sibling boxes from the current position, looking for one type.
    /// </summary>
    /// <param name="limit">
    /// The absolute offset this level of the tree ends at. Every box must fit inside it, which is
    /// what stops a declared length from sending the reader past the end of the file or into an
    /// endless loop on a zero-length box.
    /// </param>
    /// <param name="payloadStart">Where the found box's contents begin.</param>
    /// <param name="payloadLength">How long those contents are.</param>
    private static bool TryFindBox(
        Stream stream,
        uint type,
        long limit,
        out long payloadStart,
        out long payloadLength)
    {
        payloadStart = 0;
        payloadLength = 0;

        Span<byte> header = stackalloc byte[16];

        for (var scanned = 0; scanned < MaxBoxesScanned; scanned++)
        {
            var boxStart = stream.Position;

            if (boxStart + 8 > limit)
            {
                return false;
            }

            if (!ReadExactly(stream, header[..8]))
            {
                return false;
            }

            long size = BinaryPrimitives.ReadUInt32BigEndian(header[..4]);
            var boxType = BinaryPrimitives.ReadUInt32BigEndian(header[4..8]);
            long headerLength = 8;

            if (size == 1)
            {
                // A 64-bit length, carried in the eight bytes after the type.
                if (!ReadExactly(stream, header[8..16]))
                {
                    return false;
                }

                var extended = BinaryPrimitives.ReadUInt64BigEndian(header[8..16]);

                if (extended > long.MaxValue)
                {
                    return false;
                }

                size = (long)extended;
                headerLength = 16;
            }
            else if (size == 0)
            {
                // "To the end of this level", which the format allows for the last box.
                size = limit - boxStart;
            }

            // A box shorter than its own header, or one claiming to end past where this level
            // ends, is either corrupt or constructed to make the reader walk backwards.
            if (size < headerLength || boxStart + size > limit)
            {
                return false;
            }

            if (boxType == type)
            {
                payloadStart = boxStart + headerLength;
                payloadLength = size - headerLength;

                return payloadLength > 0;
            }

            stream.Position = boxStart + size;
        }

        return false;
    }

    /// <summary>
    /// Reads the timescale and the tick count out of an `mvhd` box.
    /// </summary>
    /// <remarks>
    /// Version 0 stores 32-bit times, version 1 stores 64-bit ones, and the layout is otherwise
    /// the same: creation time, modification time, timescale, duration. A timescale of zero is
    /// refused rather than divided by, and a duration of 0xFFFFFFFF means "unknown" in version 0
    /// files, which is not a length and is reported as unreadable.
    /// </remarks>
    private static bool TryReadMovieHeader(Stream stream, long length, out TimeSpan duration)
    {
        duration = default;

        if (length < 20 || length > MaxHeaderBytes)
        {
            return false;
        }

        Span<byte> header = stackalloc byte[32];
        var version = stream.ReadByte();

        if (version < 0)
        {
            return false;
        }

        // Three flag bytes, then the fields.
        if (!ReadExactly(stream, header[..3]))
        {
            return false;
        }

        long timescale;
        ulong ticks;

        if (version == 0)
        {
            if (length < 20 || !ReadExactly(stream, header[..16]))
            {
                return false;
            }

            timescale = BinaryPrimitives.ReadUInt32BigEndian(header[8..12]);
            var value = BinaryPrimitives.ReadUInt32BigEndian(header[12..16]);

            if (value == uint.MaxValue)
            {
                return false;
            }

            ticks = value;
        }
        else if (version == 1)
        {
            if (length < 32 || !ReadExactly(stream, header[..28]))
            {
                return false;
            }

            timescale = BinaryPrimitives.ReadUInt32BigEndian(header[16..20]);
            ticks = BinaryPrimitives.ReadUInt64BigEndian(header[20..28]);

            if (ticks == ulong.MaxValue)
            {
                return false;
            }
        }
        else
        {
            return false;
        }

        if (timescale <= 0 || ticks == 0)
        {
            return false;
        }

        var seconds = ticks / (double)timescale;

        // A length no clock could mean. Refused rather than clamped, because a clamped value would
        // be a measurement nobody made.
        if (!double.IsFinite(seconds) || seconds <= 0 || seconds > TimeSpan.FromDays(1).TotalSeconds)
        {
            return false;
        }

        duration = TimeSpan.FromSeconds(seconds);

        return true;
    }

    private static bool ReadExactly(Stream stream, Span<byte> buffer)
    {
        var read = 0;

        while (read < buffer.Length)
        {
            var next = stream.Read(buffer[read..]);

            if (next == 0)
            {
                return false;
            }

            read += next;
        }

        return true;
    }
}
