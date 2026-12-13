using MomentPath.Application.Moments;
using MomentPath.Domain.Moments;
using MomentPath.Infrastructure.Media;

namespace MomentPath.Infrastructure.UnitTests.Media;

/// <summary>
/// Tests for the JPEG metadata stripper.
/// </summary>
/// <remarks>
/// <para>
/// Two things are being proved, and they pull against each other. <strong>Everything private has
/// to go</strong> - which is easy to achieve by deleting too much - and <strong>the picture has to
/// come out byte-for-byte identical</strong> - which is easy to achieve by deleting too little. So
/// most tests here assert both at once: the private byte run is absent, and the compressed image
/// data is unchanged.
/// </para>
/// <para>
/// The rest are malformed files, because this is a hand-written parser reading what arrived over a
/// network. A file it cannot take apart must be refused rather than stored, since a file nobody
/// could parse is a file nobody can promise to have cleaned.
/// </para>
/// </remarks>
public sealed class JpegMetadataTests
{
    private static (byte[] Output, MediaOrientation Orientation) Strip(byte[] input)
    {
        using var destination = new MemoryStream();

        var orientation = JpegMetadata.Strip(input, destination, out var written);

        Assert.Equal(destination.Length, written);

        return (destination.ToArray(), orientation);
    }

    private static byte[] WithExif(int orientation = 1, bool bigEndian = false) =>
        JpegBuilder.Concat(
            JpegBuilder.Soi(),
            JpegBuilder.Jfif(),
            JpegBuilder.Exif(orientation, bigEndian),
            JpegBuilder.Tables(),
            JpegBuilder.ScanWithData(),
            JpegBuilder.Eoi());

    private static bool Contains(byte[] haystack, byte[] needle) =>
        haystack.AsSpan().IndexOf(needle) >= 0;

    [Fact]
    public void Strip_RemovesTheExifSegmentEntirely()
    {
        var (output, _) = Strip(WithExif());

        // The headline assertion of M-06. Not "the GPS tag is cleared" but "no byte of that
        // segment is in the file", which also covers the embedded thumbnail, the serial number
        // and the capture time - none of which are enumerated anywhere in the stripper.
        Assert.False(Contains(output, JpegBuilder.PrivateMarker));
        Assert.False(Contains(output, "Exif\0\0"u8.ToArray()));
    }

    [Fact]
    public void Strip_LeavesTheCompressedImageDataUntouched()
    {
        var (output, _) = Strip(WithExif());

        // The picture itself, tables and scan, copied verbatim. If this ever fails the stripper
        // has started re-encoding, which would mean generation loss on every upload.
        Assert.True(Contains(output, JpegBuilder.Tables()));
        Assert.True(Contains(output, JpegBuilder.ScanWithData()));
    }

    [Fact]
    public void Strip_KeepsTheFileAValidJpeg()
    {
        var (output, _) = Strip(WithExif());

        Assert.Equal(0xFF, output[0]);
        Assert.Equal(0xD8, output[1]);
        Assert.Equal(0xFF, output[^2]);
        Assert.Equal(0xD9, output[^1]);
    }

    [Fact]
    public void Strip_MakesTheFileSmaller()
    {
        var input = WithExif();
        var (output, _) = Strip(input);

        Assert.True(output.Length < input.Length);
    }

    [Theory]
    [InlineData(1, MediaOrientation.Normal)]
    [InlineData(3, MediaOrientation.Rotate180)]
    [InlineData(6, MediaOrientation.Rotate90)]
    [InlineData(8, MediaOrientation.Rotate270)]
    [InlineData(2, MediaOrientation.FlipHorizontal)]
    public void Strip_ReadsTheOrientationBeforeDestroyingIt(int tag, MediaOrientation expected)
    {
        var (_, orientation) = Strip(WithExif(tag));

        // The one piece of metadata the product needs, rescued into a column. Without this every
        // portrait photograph would display on its side after stripping.
        Assert.Equal(expected, orientation);
    }

    [Theory]
    [InlineData(6, MediaOrientation.Rotate90)]
    [InlineData(8, MediaOrientation.Rotate270)]
    public void Strip_ReadsTheOrientationFromABigEndianExifToo(int tag, MediaOrientation expected)
    {
        // "MM" rather than "II". Both are produced by real cameras, and a reader that handles one
        // returns "no rotation" for every photograph from the other - which looks like a camera
        // bug rather than a parser bug and would be chased in the wrong place.
        var (_, orientation) = Strip(WithExif(tag, bigEndian: true));

        Assert.Equal(expected, orientation);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(97)]
    [InlineData(65_535)]
    public void Strip_TreatsAnImpossibleOrientationAsNoRotation(int tag)
    {
        var (_, orientation) = Strip(WithExif(tag));

        // Refusing the upload would be wrong: a nonsensical tag is a reason to ignore the tag,
        // not to reject somebody's photograph. Inventing a rotation would be worse.
        Assert.Equal(MediaOrientation.Normal, orientation);
    }

    [Fact]
    public void Strip_AcceptsAFileWithNoMetadataAtAll()
    {
        var input = JpegBuilder.Concat(
            JpegBuilder.Soi(),
            JpegBuilder.Tables(),
            JpegBuilder.ScanWithData(),
            JpegBuilder.Eoi());

        var (output, orientation) = Strip(input);

        Assert.Equal(MediaOrientation.Normal, orientation);
        Assert.Equal(input, output);
    }

    [Fact]
    public void Strip_AcceptsExifThatStatesNoOrientation()
    {
        var input = JpegBuilder.Concat(
            JpegBuilder.Soi(),
            JpegBuilder.Exif(0, includeTag: false),
            JpegBuilder.Tables(),
            JpegBuilder.ScanWithData(),
            JpegBuilder.Eoi());

        var (output, orientation) = Strip(input);

        Assert.Equal(MediaOrientation.Normal, orientation);
        Assert.False(Contains(output, JpegBuilder.PrivateMarker));
    }

    [Fact]
    public void Strip_KeepsTheJfifHeader()
    {
        var (output, _) = Strip(WithExif());

        Assert.True(Contains(output, JpegBuilder.Jfif()));
    }

    [Fact]
    public void Strip_KeepsAnIccColourProfile()
    {
        var input = JpegBuilder.Concat(
            JpegBuilder.Soi(),
            JpegBuilder.IccProfile(),
            JpegBuilder.Tables(),
            JpegBuilder.ScanWithData(),
            JpegBuilder.Eoi());

        var (output, _) = Strip(input);

        // A colour profile describes a colour space, not a person, and a phone that tags its
        // output as Display P3 needs it to be shown correctly. Dropping every APP segment would
        // have been simpler and would have quietly shifted the colour of every photograph.
        Assert.True(Contains(output, JpegBuilder.IccProfile()));
    }

    [Fact]
    public void Strip_DropsAnApp2ThatIsNotAColourProfile()
    {
        var input = JpegBuilder.Concat(
            JpegBuilder.Soi(),
            JpegBuilder.OtherApp2(),
            JpegBuilder.Tables(),
            JpegBuilder.ScanWithData(),
            JpegBuilder.Eoi());

        var (output, _) = Strip(input);

        // The ICC exception is for ICC profiles, not for APP2. A camera's MPF block lists other
        // images inside the file, which is metadata.
        Assert.False(Contains(output, JpegBuilder.PrivateMarker));
    }

    [Fact]
    public void Strip_DropsPhotoshopsBlockAndAnyComment()
    {
        var input = JpegBuilder.Concat(
            JpegBuilder.Soi(),
            JpegBuilder.PhotoshopIrb(),
            JpegBuilder.Comment("Taken at home"),
            JpegBuilder.Tables(),
            JpegBuilder.ScanWithData(),
            JpegBuilder.Eoi());

        var (output, _) = Strip(input);

        // APP13 carries IPTC location and author fields, which is a second place the coordinate
        // hides, and a comment is free text somebody may have put anything in.
        Assert.False(Contains(output, JpegBuilder.PrivateMarker));
        Assert.False(Contains(output, "Taken at home"u8.ToArray()));
    }

    [Fact]
    public void Strip_DropsXmpWhichIsAlsoApp1()
    {
        var input = JpegBuilder.Concat(
            JpegBuilder.Soi(),
            JpegBuilder.Xmp(),
            JpegBuilder.Tables(),
            JpegBuilder.ScanWithData(),
            JpegBuilder.Eoi());

        var (output, orientation) = Strip(input);

        // XMP shares APP1 with EXIF and carries its own copy of the coordinate. It states no EXIF
        // orientation tag, which must not be read as an error.
        Assert.False(Contains(output, JpegBuilder.PrivateMarker));
        Assert.Equal(MediaOrientation.Normal, orientation);
    }

    [Fact]
    public void Strip_DropsEverythingAfterTheEndOfImageMarker()
    {
        var input = JpegBuilder.Concat(
            JpegBuilder.Soi(),
            JpegBuilder.Tables(),
            JpegBuilder.ScanWithData(),
            JpegBuilder.Eoi(),
            JpegBuilder.PrivateMarker,
            JpegBuilder.Exif(6));

        var (output, _) = Strip(input);

        // A trailer is not part of the picture. It is where a second copy of the metadata hides,
        // and in a file that arrived over a network it is also where a payload hides.
        Assert.False(Contains(output, JpegBuilder.PrivateMarker));
        Assert.Equal(0xD9, output[^1]);
    }

    [Fact]
    public void Strip_SurvivesStuffedBytesAndRestartMarkersInsideTheScan()
    {
        var (output, _) = Strip(WithExif());

        // FF 00 and FF D0 both look like the start of a segment. A stripper that stopped at
        // either would truncate the image and the result would still open in some viewers,
        // which is the worst way for this to fail.
        Assert.True(Contains(output, [0xFF, 0x00, 0x56]));
        Assert.True(Contains(output, [0xFF, 0xD0, 0x78]));
    }

    [Fact]
    public void Strip_HandlesAProgressiveFileWithSeveralScans()
    {
        var input = JpegBuilder.Concat(
            JpegBuilder.Soi(),
            JpegBuilder.Exif(6),
            JpegBuilder.Tables(),
            JpegBuilder.ScanWithData()[..^0],
            JpegBuilder.Segment(0xC4, JpegBuilder.Concat([0x01], JpegBuilder.Filler(28, 0x02))),
            JpegBuilder.ScanWithData(),
            JpegBuilder.Eoi());

        var (output, orientation) = Strip(input);

        // A progressive JPEG interleaves scans with fresh Huffman tables. Handing the marker that
        // ends one scan back to the segment loop is what makes that work; assuming the first scan
        // runs to the end of the file would lose everything after it.
        Assert.Equal(MediaOrientation.Rotate90, orientation);
        Assert.False(Contains(output, JpegBuilder.PrivateMarker));
        Assert.True(Contains(output, JpegBuilder.Filler(28, 0x02)));
    }

    [Theory]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47 })]              // a PNG
    [InlineData(new byte[] { 0xFF, 0xD8 })]                          // a JPEG with nothing in it
    [InlineData(new byte[] { 0x00 })]                                // one byte
    [InlineData(new byte[0])]                                        // nothing at all
    public void Strip_RefusesSomethingThatIsNotAJpeg(byte[] input)
    {
        Assert.Throws<MediaUnreadableException>(() => Strip(input));
    }

    [Fact]
    public void Strip_RefusesASegmentThatClaimsToBeLongerThanTheFile()
    {
        var input = JpegBuilder.Concat(
            JpegBuilder.Soi(),
            JpegBuilder.SegmentWithDeclaredLength(0xE1, JpegBuilder.PrivateMarker, 60_000),
            JpegBuilder.Eoi());

        // The shape of a parser bug being probed for. Refused, rather than read past the end of
        // the buffer or trusted far enough to copy the rest of the heap into the output.
        Assert.Throws<MediaUnreadableException>(() => Strip(input));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Strip_RefusesASegmentWhoseLengthIsTooSmallToBeReal(ushort declared)
    {
        var input = JpegBuilder.Concat(
            JpegBuilder.Soi(),
            JpegBuilder.SegmentWithDeclaredLength(0xE1, JpegBuilder.PrivateMarker, declared),
            JpegBuilder.Eoi());

        // The declared length includes its own two bytes, so anything under two would make the
        // walk run backwards and loop forever.
        Assert.Throws<MediaUnreadableException>(() => Strip(input));
    }

    [Fact]
    public void Strip_RefusesAFileThatNeverSaysTheImageEnded()
    {
        var input = JpegBuilder.Concat(
            JpegBuilder.Soi(),
            JpegBuilder.Tables(),
            JpegBuilder.Segment(0xDA, [0x01, 0x01, 0x00, 0x00, 0x3F, 0x00]),
            [0x12, 0x34, 0x56]);

        // Truncated in the image data. Storing it would mean storing a file whose tail nobody has
        // read, and the tail is exactly where an unparsed trailer would be.
        Assert.Throws<MediaUnreadableException>(() => Strip(input));
    }

    [Fact]
    public void Strip_RefusesAFileThatStopsBetweenSegments()
    {
        var input = JpegBuilder.Concat(JpegBuilder.Soi(), JpegBuilder.Jfif());

        Assert.Throws<MediaUnreadableException>(() => Strip(input));
    }

    [Fact]
    public void Strip_RefusesBytesWhereAMarkerShouldBe()
    {
        var input = JpegBuilder.Concat(
            JpegBuilder.Soi(),
            [0x12, 0x34, 0x56, 0x78],
            JpegBuilder.Eoi());

        Assert.Throws<MediaUnreadableException>(() => Strip(input));
    }
}
