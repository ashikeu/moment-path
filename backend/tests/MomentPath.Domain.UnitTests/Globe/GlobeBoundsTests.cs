using MomentPath.Domain.Common;
using MomentPath.Domain.Globe;

namespace MomentPath.Domain.UnitTests.Globe;

/// <summary>Tests for the rectangle a Globe request asks about (G-01).</summary>
/// <remarks>
/// The antimeridian cases are the ones worth reading. A box crossing it is an ordinary box that
/// happens to have its west edge east of its east edge, and the arithmetic for "is this point
/// inside?" inverts - so a type that got it wrong would return an empty map to anybody in Fiji and
/// a correct one to everybody else, which is the kind of bug that ships.
/// </remarks>
public sealed class GlobeBoundsTests
{
    private static GlobeBounds Dhaka() => GlobeBounds.Create(23.7, 23.9, 90.3, 90.5);

    /// <summary>A box across the antimeridian: west of it on the left, east of it on the right.</summary>
    private static GlobeBounds AcrossTheLine() => GlobeBounds.Create(-17, -16, 179.5, -179.5);

    [Fact]
    public void AnOrdinaryBoxKnowsWhatIsInsideIt()
    {
        var bounds = Dhaka();

        Assert.False(bounds.CrossesAntimeridian);
        Assert.True(bounds.Contains(23.8, 90.4));
        Assert.False(bounds.Contains(23.6, 90.4));
        Assert.False(bounds.Contains(23.8, 90.6));
    }

    [Fact]
    public void EveryEdgeIsInclusive()
    {
        var bounds = Dhaka();

        // A point exactly on a boundary belongs to both adjacent views, which draws it twice at
        // worst and never drops it. Dropping would be the worse failure: a Moment that disappears
        // at one zoom level and reappears at another looks like data loss.
        Assert.True(bounds.Contains(23.7, 90.3));
        Assert.True(bounds.Contains(23.9, 90.5));
    }

    [Fact]
    public void ABoxAcrossTheAntimeridianIsOrdinaryAndNotAnError()
    {
        var bounds = AcrossTheLine();

        Assert.True(bounds.CrossesAntimeridian);

        // Both sides of the line are inside it.
        Assert.True(bounds.Contains(-16.5, 179.9));
        Assert.True(bounds.Contains(-16.5, -179.9));

        // And the entire rest of the world is not, which is the half a naive implementation gets
        // backwards: with west > east, an "inside the interval" test matches nothing at all, and
        // an un-inverted one matches everything from -179.5 to 179.5.
        Assert.False(bounds.Contains(-16.5, 0));
        Assert.False(bounds.Contains(-16.5, 170));
        Assert.False(bounds.Contains(-16.5, -170));
    }

    [Fact]
    public void ABoxAcrossTheAntimeridianMeasuresItsWidthTheWayItRuns()
    {
        // One degree wide, not 359. The span is what the size limit is checked against, so getting
        // this wrong would refuse every box near the line.
        Assert.Equal(1, AcrossTheLine().LongitudeSpan, 9);
        Assert.Equal(1, AcrossTheLine().LatitudeSpan, 9);
    }

    [Fact]
    public void ABoxWhoseNorthIsBelowItsSouthIsRefused()
    {
        // Not swapped. The journey history's rule holds - answering a different question than the
        // one asked is worse than answering nothing - and silently swapping would turn a client's
        // off-by-one into a wrong map instead of a visible error.
        Assert.Throws<DomainException>(() => GlobeBounds.Create(23.9, 23.7, 90.3, 90.5));
    }

    [Fact]
    public void ABoxWithNoHeightOrNoWidthIsAllowed()
    {
        // Degenerate, and legitimate: a request for a single line or a single point is a strange
        // thing for a map to ask and a perfectly answerable question.
        var line = GlobeBounds.Create(23.8, 23.8, 90.3, 90.5);

        Assert.True(line.Contains(23.8, 90.4));
        Assert.False(line.Contains(23.81, 90.4));
    }

    [Theory]
    [InlineData(-91, 0, 0, 1)]
    [InlineData(0, 91, 0, 1)]
    [InlineData(0, 1, -181, 0)]
    [InlineData(0, 1, 0, 181)]
    [InlineData(double.NaN, 1, 0, 1)]
    [InlineData(0, 1, 0, double.NaN)]
    public void ABoxThatIsNotOnTheEarthIsRefused(
        double south,
        double north,
        double west,
        double east)
    {
        Assert.Throws<DomainException>(() => GlobeBounds.Create(south, north, west, east));
    }

    [Fact]
    public void ABoxWiderThanTheLimitIsRefusedOnEitherAxis()
    {
        const double TooFar = GlobeBounds.MaxPointQuerySpanDegrees + 1;

        var tooTall = Record.Exception(() =>
            GlobeBounds.Create(0, TooFar, 0, 1).EnsureSpanAtMost(GlobeBounds.MaxPointQuerySpanDegrees));

        var tooWide = Record.Exception(() =>
            GlobeBounds.Create(0, 1, 0, TooFar).EnsureSpanAtMost(GlobeBounds.MaxPointQuerySpanDegrees));

        Assert.IsType<DomainException>(tooTall);
        Assert.IsType<DomainException>(tooWide);

        // The message tells the client what to do, because a limit a client cannot act on is just
        // a failure.
        Assert.Contains("Zoom in", tooWide.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ABoxExactlyAtTheLimitIsAllowed()
    {
        // The boundary belongs to the allowed side. Asserted because an off-by-one here is
        // invisible until a client's zoom level lands exactly on it.
        var bounds = GlobeBounds.Create(
            0,
            GlobeBounds.MaxPointQuerySpanDegrees,
            0,
            GlobeBounds.MaxPointQuerySpanDegrees);

        bounds.EnsureSpanAtMost(GlobeBounds.MaxPointQuerySpanDegrees);

        Assert.Equal(GlobeBounds.MaxPointQuerySpanDegrees, bounds.LatitudeSpan, 9);
    }

    [Fact]
    public void AWideBoxIsARectangleEvenThoughThePointQueryRefusesIt()
    {
        // **The span moved out of the constructor when clusters arrived, and this is what that
        // means.** A box spanning the world is a perfectly well-formed rectangle; it is only the
        // query that names every Moment it found that cannot answer one. Constructing it has to
        // succeed, because a cell at the coarsest zoom is itself 180 degrees wide and is described
        // by this same type.
        var world = GlobeBounds.Create(-90, 90, -180, 180);

        Assert.Equal(180, world.LatitudeSpan, 9);
        Assert.Equal(360, world.LongitudeSpan, 9);

        Assert.Throws<DomainException>(() =>
            world.EnsureSpanAtMost(GlobeBounds.MaxPointQuerySpanDegrees));
    }

    [Fact]
    public void AWideBoxAcrossTheAntimeridianIsStillMeasuredCorrectly()
    {
        // The limit and the wrap interacting: this box is 2 degrees wide and would be 358 if the
        // span were computed the naive way, so it is allowed only because the wrap is handled.
        var bounds = GlobeBounds.Create(0, 1, 179, -179);

        Assert.True(bounds.CrossesAntimeridian);
        Assert.Equal(2, bounds.LongitudeSpan, 9);
    }
}
