using MomentPath.Infrastructure.Media;

namespace MomentPath.Infrastructure.UnitTests.Media;

/// <summary>
/// Tests for the MP4 duration reader.
/// </summary>
/// <remarks>
/// This is the code that makes M-03 a server-side limit, so the first test is that it reads a real
/// duration and most of the rest are that it refuses to invent one. It is also a hand-written
/// parser of attacker-controlled input, which is why the malformed cases outnumber the valid ones:
/// a box that claims to end past the end of the file, a box shorter than its own header, a
/// timescale of zero, a duration no clock could mean. Every one of those is a file no encoder
/// produces and an attacker can.
/// </remarks>
public sealed class Mp4DurationTests
{
    private static bool TryRead(byte[] bytes, out TimeSpan duration)
    {
        using var stream = new MemoryStream(bytes);

        return Mp4Duration.TryRead(stream, out duration);
    }

    [Theory]
    [InlineData(1_000u, 14_500u, 14.5)]
    [InlineData(90_000u, 1_350_000u, 15)]
    [InlineData(600u, 6_000u, 10)]
    [InlineData(30_000u, 450_450u, 15.015)]
    public void TryRead_ReadsTheDurationTheFileStates(uint timescale, uint ticks, double seconds)
    {
        Assert.True(TryRead(Mp4Builder.WithDuration(timescale, ticks), out var duration));
        Assert.Equal(seconds, duration.TotalSeconds, 3);
    }

    [Fact]
    public void TryRead_ReadsThe64BitForm()
    {
        // Version 1 headers are what a long recording uses. The product's videos are 15 seconds,
        // but the file it is handed is whatever arrives.
        Assert.True(TryRead(Mp4Builder.WithDuration64(90_000, 1_350_000), out var duration));
        Assert.Equal(15, duration.TotalSeconds, 3);
    }

    [Fact]
    public void TryRead_FindsMoovAfterOtherBoxes()
    {
        // Real files put mdat before moov as often as after it, and mdat is the big one.
        var bytes = Mp4Builder.Concat(
            Mp4Builder.Ftyp(),
            Mp4Builder.Box("free", new byte[32]),
            Mp4Builder.Box("mdat", new byte[256]),
            Mp4Builder.Box("moov", Mp4Builder.MovieHeaderVersion0(1_000, 9_000)));

        Assert.True(TryRead(bytes, out var duration));
        Assert.Equal(9, duration.TotalSeconds, 3);
    }

    [Fact]
    public void TryRead_FindsMvhdAfterOtherBoxesInsideMoov()
    {
        var moov = Mp4Builder.Box(
            "moov",
            Mp4Builder.Concat(
                Mp4Builder.Box("udta", new byte[16]),
                Mp4Builder.MovieHeaderVersion0(1_000, 3_000)));

        Assert.True(TryRead(Mp4Builder.Concat(Mp4Builder.Ftyp(), moov), out var duration));
        Assert.Equal(3, duration.TotalSeconds, 3);
    }

    [Fact]
    public void TryRead_HandlesThe64BitLengthForm()
    {
        var moov = Mp4Builder.BoxWithExtendedSize(
            "moov",
            Mp4Builder.MovieHeaderVersion0(1_000, 12_000));

        Assert.True(TryRead(Mp4Builder.Concat(Mp4Builder.Ftyp(), moov), out var duration));
        Assert.Equal(12, duration.TotalSeconds, 3);
    }

    [Fact]
    public void TryRead_HandlesABoxThatRunsToTheEndOfTheFile()
    {
        // A declared length of zero means "to the end of this level", which the format allows for
        // the last box in a file.
        var moov = Mp4Builder.BoxWithDeclaredSize(
            "moov",
            Mp4Builder.MovieHeaderVersion0(1_000, 7_000),
            declaredSize: 0);

        Assert.True(TryRead(Mp4Builder.Concat(Mp4Builder.Ftyp(), moov), out var duration));
        Assert.Equal(7, duration.TotalSeconds, 3);
    }

    [Fact]
    public void TryRead_RefusesAFileWithNoMovieBox()
    {
        var bytes = Mp4Builder.Concat(Mp4Builder.Ftyp(), Mp4Builder.Box("mdat", new byte[64]));

        Assert.False(TryRead(bytes, out _));
    }

    [Fact]
    public void TryRead_RefusesAMovieBoxWithNoHeader()
    {
        var moov = Mp4Builder.Box("moov", Mp4Builder.Box("udta", new byte[16]));

        Assert.False(TryRead(Mp4Builder.Concat(Mp4Builder.Ftyp(), moov), out _));
    }

    [Fact]
    public void TryRead_RefusesATimescaleOfZero()
    {
        // Division by it would be an exception, and defaulting it would be a measurement nobody
        // made.
        Assert.False(TryRead(Mp4Builder.WithDuration(0, 14_000), out _));
    }

    [Fact]
    public void TryRead_RefusesADurationOfZero()
    {
        Assert.False(TryRead(Mp4Builder.WithDuration(1_000, 0), out _));
    }

    [Fact]
    public void TryRead_RefusesTheUnknownDurationSentinel()
    {
        // 0xFFFFFFFF in a version 0 header means "not known", which is not a length. Treating it
        // as one would store a video of 49 days as a fact.
        Assert.False(TryRead(Mp4Builder.WithDuration(1_000, uint.MaxValue), out _));
    }

    [Fact]
    public void TryRead_RefusesALengthNoClockCouldMean()
    {
        // Over a day, from a plausible-looking timescale and tick count.
        Assert.False(TryRead(Mp4Builder.WithDuration(1, 200_000), out _));
    }

    [Fact]
    public void TryRead_RefusesABoxClaimingToEndPastTheEndOfTheFile()
    {
        var moov = Mp4Builder.BoxWithDeclaredSize(
            "moov",
            Mp4Builder.MovieHeaderVersion0(1_000, 5_000),
            declaredSize: 1_000_000);

        Assert.False(TryRead(Mp4Builder.Concat(Mp4Builder.Ftyp(), moov), out _));
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(4u)]
    [InlineData(7u)]
    public void TryRead_RefusesABoxShorterThanItsOwnHeader(uint declaredSize)
    {
        // The case that would walk the reader backwards for ever. A declared size of zero is only
        // legal as "to the end", which is what makes a first box of zero length harmless and a
        // mid-file one of four bytes not.
        var bytes = Mp4Builder.Concat(
            Mp4Builder.BoxWithDeclaredSize("free", new byte[8], declaredSize),
            Mp4Builder.Box("moov", Mp4Builder.MovieHeaderVersion0(1_000, 5_000)));

        Assert.False(TryRead(bytes, out _));
    }

    [Fact]
    public void TryRead_RefusesAMovieHeaderOfAnUnknownVersion()
    {
        var header = Mp4Builder.MovieHeaderVersion0(1_000, 5_000);

        // Byte 8 is the version, after the box's own length and type.
        header[8] = 9;

        Assert.False(TryRead(Mp4Builder.Concat(Mp4Builder.Ftyp(), Mp4Builder.Box("moov", header)), out _));
    }

    [Fact]
    public void TryRead_RefusesATruncatedFile()
    {
        var bytes = Mp4Builder.WithDuration(1_000, 14_000);

        Assert.False(TryRead(bytes[..(bytes.Length - 40)], out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(64)]
    public void TryRead_RefusesBytesThatAreNotAnMp4AtAll(int length)
    {
        Assert.False(TryRead(new byte[length], out _));
    }

    [Fact]
    public void TryRead_RefusesAStreamItCannotSeek()
    {
        using var stream = new UnseekableStream(Mp4Builder.WithDuration(1_000, 14_000));

        // It never has to: the bytes are on disk by the time it runs. Refusing is better than
        // reading a prefix and guessing.
        Assert.False(Mp4Duration.TryRead(stream, out _));
    }

    [Fact]
    public void TryRead_DoesNotHangOnAFileOfManyTinyBoxes()
    {
        // The bound on how many siblings it will walk, exercised. Without it, a file of a hundred
        // thousand eight-byte boxes is a way to spend a server's afternoon.
        var boxes = Enumerable.Range(0, 2_000)
            .Select(_ => Mp4Builder.Box("free", []))
            .ToArray();

        var bytes = Mp4Builder.Concat(
            Mp4Builder.Concat(boxes),
            Mp4Builder.Box("moov", Mp4Builder.MovieHeaderVersion0(1_000, 5_000)));

        Assert.False(TryRead(bytes, out _));
    }

    private sealed class UnseekableStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }
}
