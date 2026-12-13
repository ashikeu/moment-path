using System.Buffers.Binary;

using MomentPath.Application.Moments;

namespace MomentPath.Infrastructure.Media;

/// <summary>
/// Removes the metadata boxes from an MP4 without moving a single byte of it.
/// </summary>
/// <remarks>
/// <para>
/// <strong>A video from a phone camera carries the exact coordinate too</strong>, and people
/// usually do not know it. Android writes a <c>&#169;xyz</c> atom holding the latitude and
/// longitude into the <c>udta</c> box; iOS does the same, and both also write the device model and
/// the capture time. So M-06 applies to video exactly as it applies to a photograph, and a video
/// whose JSON carries a coordinate degraded to a kilometre while its container carries the real one
/// to six decimal places is not protected at all.
/// </para>
/// <para>
/// <strong>The boxes are overwritten in place rather than removed, and that is the whole trick.</strong>
/// An MP4's sample tables (<c>stco</c>, <c>co64</c>) locate every frame of audio and video by its
/// <em>absolute offset from the start of the file</em>. Deleting bytes from anywhere before the
/// media data shifts all of those offsets and produces a file that is the right length, passes a
/// box-structure check, and plays nothing. Rewriting the offset tables to compensate is possible
/// and is how a real remuxer does it; it is also a far larger piece of machinery to get wrong, and
/// getting it wrong corrupts a user's video irreversibly.
/// </para>
/// <para>
/// So instead each metadata box keeps its exact size and position, its four-character type is
/// changed to <c>free</c>, and its contents are overwritten with zeroes. <c>free</c> is the
/// format's own name for "ignorable padding" (ISO/IEC 14496-12), so every player skips it, every
/// offset in the file stays true, and the coordinate is gone from the disk rather than merely
/// unreferenced. The cost is that the file stays as long as it was, carrying a few hundred zeroed
/// bytes. That is a trade worth making: a kilobyte of padding against a class of bug that silently
/// destroys video.
/// </para>
/// <para>
/// <strong>What is neutralised:</strong> <c>udta</c> (user data - the GPS atom, the device, the
/// capture time), <c>meta</c> (the iTunes-style metadata tree, and where XMP usually sits), and
/// <c>uuid</c> (the extension box that writers use for XMP and vendor blobs, which is where a
/// second copy of the location tends to be). All three at every level of the tree where they are
/// found, because <c>udta</c> appears both inside <c>moov</c> and inside each <c>trak</c>.
/// </para>
/// <para>
/// <strong><c>mdat</c> is never descended into.</strong> It holds the compressed audio and video,
/// in which the four bytes <c>udta</c> occur by coincidence all the time. A walker that treated
/// media data as a box tree would eventually "neutralise" a run of frames, which is the one
/// outcome worse than leaving metadata in place.
/// </para>
/// <para>
/// Like <see cref="Mp4Duration"/> and <see cref="JpegMetadata"/>, this treats the file as hostile:
/// every box length is checked against the space its parent has left, the descent is depth-limited,
/// the total number of boxes examined is capped, and nothing in the file sizes an allocation. A
/// file it cannot parse is left **unchanged** and reported, rather than partially rewritten.
/// </para>
/// </remarks>
internal static class Mp4Metadata
{
    /// <summary>How deep into the box tree it will descend.</summary>
    /// <remarks>
    /// The deepest real path it needs is <c>moov/trak/mdia/minf/stbl</c>, which is five. Twelve
    /// leaves generous room for an unusual but honest file while making a maliciously nested one
    /// terminate.
    /// </remarks>
    private const int MaxDepth = 12;

    /// <summary>How many boxes in total it will examine before giving up.</summary>
    private const int MaxBoxes = 4096;

    private const int HeaderBytes = 8;

    private const uint Free = 0x6672_6565; // "free"
    private const uint Udta = 0x7564_7461; // "udta"
    private const uint Meta = 0x6D65_7461; // "meta"
    private const uint Uuid = 0x7575_6964; // "uuid"
    private const uint Mdat = 0x6D64_6174; // "mdat"

    /// <summary>
    /// The boxes whose contents are other boxes, and so are worth walking into.
    /// </summary>
    /// <remarks>
    /// A whitelist rather than "anything that looks like it parses", because the only way to know
    /// that a box's payload is a child box list and not compressed data is to know the box. An
    /// unknown box is skipped over, which is exactly what the format tells readers to do.
    /// </remarks>
    private static readonly uint[] Containers =
    [
        0x6D6F_6F76, // moov
        0x7472_616B, // trak
        0x6D64_6961, // mdia
        0x6D69_6E66, // minf
        0x7374_626C, // stbl
        0x6564_7473, // edts
        0x6469_6E66, // dinf
        0x6D76_6578, // mvex
        0x6D6F_6F66, // moof
        0x7472_6166, // traf
    ];

    /// <summary>
    /// Overwrites every metadata box in the file, and reports how many it overwrote.
    /// </summary>
    /// <param name="file">
    /// An open, seekable, writable stream over the stored file. Written in place: the length does
    /// not change and no byte moves.
    /// </param>
    /// <returns>
    /// How many boxes were neutralised, which is zero for a video whose camera wrote none. Zero is
    /// a perfectly ordinary result and never an error.
    /// </returns>
    /// <exception cref="MediaUnreadableException">
    /// The box structure could not be walked. Nothing has been written when this is thrown, so the
    /// caller still holds the original bytes and can refuse the upload rather than store a file
    /// whose metadata nobody has inspected.
    /// </exception>
    public static int Neutralise(Stream file)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (!file.CanSeek || !file.CanRead)
        {
            throw new MediaUnreadableException("That video could not be read back to be cleaned.");
        }

        // Two passes on purpose. The first only reads, so a file that turns out to be unparseable
        // is still exactly as it arrived - and a half-cleaned video is worse than a refused one.
        var targets = new List<(long Offset, long HeaderLength, long BoxLength)>();

        Walk(file, 0, file.Length, 0, targets, new BoxBudget());

        if (targets.Count == 0)
        {
            return 0;
        }

        if (!file.CanWrite)
        {
            throw new MediaUnreadableException("That video could not be cleaned.");
        }

        Span<byte> freeType = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(freeType, Free);

        var zeroes = new byte[8192];

        foreach (var (offset, headerLength, boxLength) in targets)
        {
            // The type field is the second word of the header, whether the size was 32- or 64-bit.
            file.Seek(offset + 4, SeekOrigin.Begin);
            file.Write(freeType);

            var payloadStart = offset + headerLength;
            var remaining = boxLength - headerLength;

            file.Seek(payloadStart, SeekOrigin.Begin);

            while (remaining > 0)
            {
                var chunk = (int)Math.Min(remaining, zeroes.Length);

                file.Write(zeroes, 0, chunk);
                remaining -= chunk;
            }
        }

        file.Flush();

        return targets.Count;
    }

    private sealed class BoxBudget
    {
        public int Examined { get; set; }
    }

    private static void Walk(
        Stream file,
        long start,
        long end,
        int depth,
        List<(long Offset, long HeaderLength, long BoxLength)> targets,
        BoxBudget budget)
    {
        if (depth > MaxDepth)
        {
            return;
        }

        var position = start;
        Span<byte> header = stackalloc byte[16];

        while (position + HeaderBytes <= end)
        {
            if (++budget.Examined > MaxBoxes)
            {
                throw new MediaUnreadableException("That video has an unreasonable structure.");
            }

            file.Seek(position, SeekOrigin.Begin);
            ReadExactly(file, header[..HeaderBytes]);

            var declaredSize = BinaryPrimitives.ReadUInt32BigEndian(header);
            var type = BinaryPrimitives.ReadUInt32BigEndian(header[4..]);

            long boxLength;
            long headerLength = HeaderBytes;

            if (declaredSize == 1)
            {
                // A 64-bit length follows the type, for a box larger than 4 GiB. Only `mdat` is
                // ever this big in practice, but the form is legal for any box.
                if (position + 16 > end)
                {
                    throw new MediaUnreadableException("That video ended inside a box header.");
                }

                file.Seek(position + HeaderBytes, SeekOrigin.Begin);
                ReadExactly(file, header[..8]);

                var largeSize = BinaryPrimitives.ReadUInt64BigEndian(header);

                if (largeSize > long.MaxValue)
                {
                    throw new MediaUnreadableException("That video declared an impossible box.");
                }

                boxLength = (long)largeSize;
                headerLength = 16;
            }
            else if (declaredSize == 0)
            {
                // "To the end of the enclosing box", which is legal for the last box only.
                boxLength = end - position;
            }
            else
            {
                boxLength = declaredSize;
            }

            if (boxLength < headerLength || position + boxLength > end)
            {
                throw new MediaUnreadableException("That video declared a bad box length.");
            }

            if (type is Udta or Meta or Uuid)
            {
                targets.Add((position, headerLength, boxLength));
            }
            else if (type != Mdat && Array.IndexOf(Containers, type) >= 0)
            {
                Walk(
                    file,
                    position + headerLength,
                    position + boxLength,
                    depth + 1,
                    targets,
                    budget);
            }

            position += boxLength;
        }
    }

    private static void ReadExactly(Stream file, Span<byte> buffer)
    {
        var read = 0;

        while (read < buffer.Length)
        {
            var taken = file.Read(buffer[read..]);

            if (taken == 0)
            {
                throw new MediaUnreadableException("That video ended unexpectedly.");
            }

            read += taken;
        }
    }
}
