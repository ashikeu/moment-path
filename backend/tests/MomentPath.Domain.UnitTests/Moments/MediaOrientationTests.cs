using MomentPath.Domain.Moments;

namespace MomentPath.Domain.UnitTests.Moments;

/// <summary>
/// Tests for the orientation a stripped photograph carries instead of its EXIF tag.
/// </summary>
/// <remarks>
/// Small, and worth having because the eight cases are easy to get subtly wrong and the symptom is
/// a sideways photograph rather than an exception. The derived helpers exist so that no surface has
/// to work out for itself which of the eight exchange width and height - and it is exactly that
/// kind of eight-way reasoning, repeated in several places, that ends up disagreeing with itself.
/// </remarks>
public sealed class MediaOrientationTests
{
    [Theory]
    [InlineData(MediaOrientation.Normal, false)]
    [InlineData(MediaOrientation.FlipHorizontal, false)]
    [InlineData(MediaOrientation.Rotate180, false)]
    [InlineData(MediaOrientation.FlipVertical, false)]
    [InlineData(MediaOrientation.Transpose, true)]
    [InlineData(MediaOrientation.Rotate90, true)]
    [InlineData(MediaOrientation.Transverse, true)]
    [InlineData(MediaOrientation.Rotate270, true)]
    public void SwapsDimensions_IsTrueForTheQuarterTurns(
        MediaOrientation orientation,
        bool expected)
    {
        // A 4:3 file is a 3:4 picture under a quarter turn, which is what any layout that reserves
        // space for a thumbnail before the bytes arrive has to know.
        Assert.Equal(expected, orientation.SwapsDimensions());
    }

    [Theory]
    [InlineData(MediaOrientation.Normal, 0)]
    [InlineData(MediaOrientation.Rotate90, 90)]
    [InlineData(MediaOrientation.Rotate180, 180)]
    [InlineData(MediaOrientation.Rotate270, 270)]
    [InlineData(MediaOrientation.FlipHorizontal, 0)]
    [InlineData(MediaOrientation.Transpose, 90)]
    [InlineData(MediaOrientation.FlipVertical, 180)]
    [InlineData(MediaOrientation.Transverse, 270)]
    public void ClockwiseDegrees_IgnoresMirroring(MediaOrientation orientation, int expected)
    {
        Assert.Equal(expected, orientation.ClockwiseDegrees());
    }

    [Theory]
    [InlineData(MediaOrientation.Normal, false)]
    [InlineData(MediaOrientation.Rotate90, false)]
    [InlineData(MediaOrientation.Rotate180, false)]
    [InlineData(MediaOrientation.Rotate270, false)]
    [InlineData(MediaOrientation.FlipHorizontal, true)]
    [InlineData(MediaOrientation.FlipVertical, true)]
    [InlineData(MediaOrientation.Transpose, true)]
    [InlineData(MediaOrientation.Transverse, true)]
    public void IsMirrored_NamesTheFourAMirrorSelfieProduces(
        MediaOrientation orientation,
        bool expected)
    {
        // Carried faithfully rather than flattened to a rotation: a mirrored photograph shown
        // unmirrored is wrong in a way its owner can see immediately.
        Assert.Equal(expected, orientation.IsMirrored());
    }

    [Theory]
    [InlineData(1, MediaOrientation.Normal)]
    [InlineData(6, MediaOrientation.Rotate90)]
    [InlineData(8, MediaOrientation.Rotate270)]
    public void FromExifValue_TakesTheTagAtItsWord(int value, MediaOrientation expected)
    {
        Assert.Equal(expected, MediaOrientationExtensions.FromExifValue(value));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void FromExifValue_TreatsNonsenseAsSilence(int value)
    {
        // This number comes out of an attacker-controlled file. "This photograph's orientation is
        // 2,000,000,000" is a reason to ignore the tag, not to refuse somebody's photograph - and
        // certainly not a reason to throw from inside an upload.
        Assert.Equal(MediaOrientation.Normal, MediaOrientationExtensions.FromExifValue(value));
    }

    [Fact]
    public void TheNumbersAreTheExifNumbers()
    {
        // Load-bearing, and the reason this test exists at all: the column is compared against raw
        // tag values, so a renumbering here would silently rotate every stored photograph. They
        // are also persisted, which makes renumbering a migration rather than an edit.
        Assert.Equal(1, (int)MediaOrientation.Normal);
        Assert.Equal(3, (int)MediaOrientation.Rotate180);
        Assert.Equal(6, (int)MediaOrientation.Rotate90);
        Assert.Equal(8, (int)MediaOrientation.Rotate270);
    }
}
