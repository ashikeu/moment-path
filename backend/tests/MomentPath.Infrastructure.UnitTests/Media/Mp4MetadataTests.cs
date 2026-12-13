using MomentPath.Application.Moments;
using MomentPath.Infrastructure.Media;

namespace MomentPath.Infrastructure.UnitTests.Media;

/// <summary>
/// Tests for the MP4 metadata neutraliser.
/// </summary>
/// <remarks>
/// <para>
/// Three properties, and the second is the one that makes this design unusual. <strong>The
/// coordinate must be gone.</strong> <strong>Not one byte may move</strong>, because the sample
/// tables locate every frame by absolute file offset and a video whose offsets have shifted plays
/// nothing while looking perfectly well-formed. And <strong>the file must still parse</strong>
/// afterwards, which is checked by reading the duration back out of it - the same reader the
/// 15-second limit depends on.
/// </para>
/// <para>
/// The test that matters most is the one about <c>mdat</c>. Four given bytes occur all the time in
/// compressed video, so a walker that treated media data as a box tree would eventually overwrite
/// frames with zeroes - destroying a user's recording in the name of privacy.
/// </para>
/// </remarks>
public sealed class Mp4MetadataTests
{
    private static (byte[] Output, int Count) Neutralise(byte[] input)
    {
        using var stream = new MemoryStream();

        stream.Write(input);
        stream.Position = 0;

        var count = Mp4Metadata.Neutralise(stream);

        return (stream.ToArray(), count);
    }

    private static bool Contains(byte[] haystack, byte[] needle) =>
        haystack.AsSpan().IndexOf(needle) >= 0;

    private static byte[] WithUserData() =>
        Mp4Builder.Concat(
            Mp4Builder.Ftyp(),
            Mp4Builder.Box(
                "moov",
                Mp4Builder.Concat(
                    Mp4Builder.MovieHeaderVersion0(1_000, 14_500),
                    Mp4Builder.UserData())));

    [Fact]
    public void Neutralise_RemovesTheLocationAtom()
    {
        var (output, count) = Neutralise(WithUserData());

        Assert.Equal(1, count);
        Assert.False(Contains(output, Mp4Builder.PrivateMarker));
    }

    [Fact]
    public void Neutralise_ChangesNotOneByteOfTheFileLength()
    {
        var input = WithUserData();
        var (output, _) = Neutralise(input);

        // The property the whole design exists to keep. Every frame of audio and video is located
        // by its absolute offset from the start of the file, so removing bytes rather than
        // overwriting them produces a well-formed video that plays nothing.
        Assert.Equal(input.Length, output.Length);
    }

    [Fact]
    public void Neutralise_LeavesTheFileReadableByTheDurationReader()
    {
        var (output, _) = Neutralise(WithUserData());

        using var stream = new MemoryStream(output);

        // The structural check, done with the reader M-03 actually depends on rather than with an
        // assertion about bytes. If the tree were broken this would stop being able to find mvhd.
        Assert.True(Mp4Duration.TryRead(stream, out var duration));
        Assert.Equal(14.5, duration.TotalSeconds, 3);
    }

    [Fact]
    public void Neutralise_RenamesTheBoxToFreeSoPlayersSkipIt()
    {
        var (output, _) = Neutralise(WithUserData());

        // "free" is the format's own name for ignorable padding, so every player steps over the
        // hole rather than trying to read zeroes as user data.
        Assert.True(Contains(output, "free"u8.ToArray()));
        Assert.False(Contains(output, "udta"u8.ToArray()));
    }

    [Fact]
    public void Neutralise_ClearsTheMetadataTreeAndExtensionBoxes()
    {
        var input = Mp4Builder.Concat(
            Mp4Builder.Ftyp(),
            Mp4Builder.ExtensionBox(),
            Mp4Builder.Box(
                "moov",
                Mp4Builder.Concat(
                    Mp4Builder.MovieHeaderVersion0(1_000, 1_000),
                    Mp4Builder.Metadata())));

        var (output, count) = Neutralise(input);

        // Three places the coordinate hides, not one. XMP in a uuid box is the one people forget,
        // because it is not where any specification says metadata goes.
        Assert.Equal(2, count);
        Assert.False(Contains(output, Mp4Builder.PrivateMarker));
        Assert.Equal(input.Length, output.Length);
    }

    [Fact]
    public void Neutralise_FindsUserDataInsideEachTrack()
    {
        var input = Mp4Builder.Concat(
            Mp4Builder.Ftyp(),
            Mp4Builder.Box(
                "moov",
                Mp4Builder.Concat(
                    Mp4Builder.MovieHeaderVersion0(1_000, 1_000),
                    Mp4Builder.Box("trak", Mp4Builder.UserData()),
                    Mp4Builder.Box("trak", Mp4Builder.UserData()),
                    Mp4Builder.UserData())));

        var (output, count) = Neutralise(input);

        // udta appears inside moov and inside every trak, so stopping at the first one found -
        // or looking only at the top level - leaves copies behind.
        Assert.Equal(3, count);
        Assert.False(Contains(output, Mp4Builder.PrivateMarker));
    }

    [Fact]
    public void Neutralise_FindsUserDataNestedDeepInsideATrack()
    {
        var input = Mp4Builder.Concat(
            Mp4Builder.Ftyp(),
            Mp4Builder.Box(
                "moov",
                Mp4Builder.Box(
                    "trak",
                    Mp4Builder.Box(
                        "mdia",
                        Mp4Builder.Box("minf", Mp4Builder.Box("stbl", Mp4Builder.UserData()))))));

        var (_, count) = Neutralise(input);

        Assert.Equal(1, count);
    }

    [Fact]
    public void Neutralise_NeverWalksIntoMediaData()
    {
        var input = Mp4Builder.Concat(
            Mp4Builder.Ftyp(),
            Mp4Builder.Box("moov", Mp4Builder.MovieHeaderVersion0(1_000, 1_000)),
            Mp4Builder.MediaDataThatLooksLikeBoxes());

        var (output, count) = Neutralise(input);

        // The most important test in this file. Compressed video contains every four-byte
        // sequence sooner or later, so a walker that descended into mdat would eventually
        // overwrite frames with zeroes - destroying a recording in the name of protecting it.
        Assert.Equal(0, count);
        Assert.Equal(input, output);
    }

    [Fact]
    public void Neutralise_LeavesAFileWithNoMetadataExactlyAsItArrived()
    {
        var input = Mp4Builder.WithDuration(1_000, 14_500);
        var (output, count) = Neutralise(input);

        // Zero is an ordinary answer, not a failure. A video with nothing to strip must come out
        // byte-identical, or every upload would be rewritten for no reason.
        Assert.Equal(0, count);
        Assert.Equal(input, output);
    }

    [Fact]
    public void Neutralise_WalksTheSixtyFourBitLengthForm()
    {
        var input = Mp4Builder.Concat(
            Mp4Builder.Ftyp(),
            Mp4Builder.BoxWithExtendedSize(
                "moov",
                Mp4Builder.Concat(
                    Mp4Builder.MovieHeaderVersion0(1_000, 1_000),
                    Mp4Builder.UserData())));

        var (output, count) = Neutralise(input);

        // A box over 4 GiB declares its length differently, and the type still sits in the same
        // place - which is why the rename writes at offset 4 whichever form was used.
        Assert.Equal(1, count);
        Assert.False(Contains(output, Mp4Builder.PrivateMarker));
        Assert.Equal(input.Length, output.Length);
    }

    [Fact]
    public void Neutralise_HandlesTheLastBoxRunningToTheEndOfTheFile()
    {
        var input = Mp4Builder.Concat(
            Mp4Builder.Ftyp(),
            Mp4Builder.BoxWithDeclaredSize(
                "moov",
                Mp4Builder.Concat(
                    Mp4Builder.MovieHeaderVersion0(1_000, 1_000),
                    Mp4Builder.UserData()),
                0));

        var (output, count) = Neutralise(input);

        // A declared length of zero legally means "to the end of the enclosing box", which some
        // writers use for the last box. Treating it as an empty box would skip everything in it.
        Assert.Equal(1, count);
        Assert.False(Contains(output, Mp4Builder.PrivateMarker));
    }

    [Fact]
    public void Neutralise_RefusesABoxThatClaimsToEndPastTheEndOfTheFile()
    {
        var input = Mp4Builder.Concat(
            Mp4Builder.Ftyp(),
            Mp4Builder.BoxWithDeclaredSize("moov", Mp4Builder.UserData(), 900_000));

        Assert.Throws<MediaUnreadableException>(() => Neutralise(input));
    }

    [Theory]
    [InlineData(2u)]
    [InlineData(7u)]
    public void Neutralise_RefusesABoxShorterThanItsOwnHeader(uint declared)
    {
        var input = Mp4Builder.Concat(
            Mp4Builder.Ftyp(),
            Mp4Builder.BoxWithDeclaredSize("moov", Mp4Builder.UserData(), declared));

        // A length under eight would make the walk run backwards and loop forever.
        Assert.Throws<MediaUnreadableException>(() => Neutralise(input));
    }

    [Fact]
    public void Neutralise_LeavesTheFileUntouchedWhenItRefuses()
    {
        var input = Mp4Builder.Concat(
            Mp4Builder.Ftyp(),
            Mp4Builder.Box("moov", Mp4Builder.UserData()),
            Mp4Builder.BoxWithDeclaredSize("free", [1, 2, 3], 900_000));

        using var stream = new MemoryStream();

        stream.Write(input);
        stream.Position = 0;

        Assert.Throws<MediaUnreadableException>(() => Mp4Metadata.Neutralise(stream));

        // The reason the walk reads before it writes. A half-cleaned video is worse than a refused
        // one, and the caller can only refuse honestly if it still holds the original bytes.
        Assert.Equal(input, stream.ToArray());
    }

    [Fact]
    public void Neutralise_RefusesAFileBuiltToMakeTheWalkerWork()
    {
        var payload = Mp4Builder.UserData();

        // Thousands of sibling boxes: cheap to write, and an invitation to spend a request's
        // budget walking them.
        for (var i = 0; i < 12; i++)
        {
            payload = Mp4Builder.Concat(payload, payload);
        }

        var input = Mp4Builder.Concat(Mp4Builder.Ftyp(), Mp4Builder.Box("moov", payload));

        Assert.Throws<MediaUnreadableException>(() => Neutralise(input));
    }

    [Fact]
    public void Neutralise_RefusesAStreamItCannotSeek()
    {
        using var stream = new UnseekableStream();

        Assert.Throws<MediaUnreadableException>(() => Mp4Metadata.Neutralise(stream));
    }

    private sealed class UnseekableStream : MemoryStream
    {
        public override bool CanSeek => false;
    }
}
