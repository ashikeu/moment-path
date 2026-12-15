using MomentPath.Domain.Common;
using MomentPath.Domain.Globe;
using MomentPath.Domain.Moments;

namespace MomentPath.Domain.UnitTests.Globe;

/// <summary>Tests for what a Globe request may ask for beyond the box (G-01).</summary>
/// <remarks>
/// <strong>The privacy content of this type is an absence, so the tests for it are too.</strong>
/// There is no coordinate here and no way to reach one, which is why there is nothing in this file
/// resembling <c>GlobeBoundsTests</c>' box-shrinking arguments. What is tested instead is that the
/// predicate the database runs and the predicate the domain states are the same predicate, since
/// the whole surface rests on a count and a list meaning the same thing.
/// </remarks>
public sealed class GlobeFilterTests
{
    private static readonly DateTimeOffset Noon =
        new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AnUnfilteredRequestAsksForNothingBeyondTheBox()
    {
        var filter = GlobeFilter.Unfiltered;

        Assert.True(filter.IsUnfiltered);
        Assert.Null(filter.CapturedAfter);
        Assert.Null(filter.CapturedBefore);
        Assert.Equal(PublicMediaFilter.Any, filter.Media);

        // And it matches everything, which is what lets the store return the queryable untouched.
        Assert.True(filter.Matches(Noon, null));
        Assert.True(filter.Matches(Noon, MomentMediaKind.Photo));
        Assert.True(filter.Matches(DateTimeOffset.MinValue, MomentMediaKind.Video));
    }

    [Fact]
    public void AnyOneThingAskedForMakesTheRequestFiltered()
    {
        // IsUnfiltered decides whether the store adds predicates at all, so each of the three
        // fields has to be able to turn it off on its own.
        Assert.False(GlobeFilter.Create(Noon, null, PublicMediaFilter.Any).IsUnfiltered);
        Assert.False(GlobeFilter.Create(null, Noon, PublicMediaFilter.Any).IsUnfiltered);
        Assert.False(GlobeFilter.Create(null, null, PublicMediaFilter.Photos).IsUnfiltered);
    }

    [Fact]
    public void AWindowGivenTheWrongWayRoundIsRefusedRatherThanSwapped()
    {
        // **The journey list answers this mistake with an empty list; Globe refuses it.** The
        // difference is what an empty answer claims: a user's own empty history is a fact they
        // already know, and an empty Globe says nothing has been shared publicly in this part of
        // the world, which is a claim about everybody else.
        var refusal = Assert.Throws<DomainException>(() =>
            GlobeFilter.Create(Noon, Noon.AddHours(-1), PublicMediaFilter.Any));

        Assert.Contains("before its start", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AWindowOfZeroLengthIsAnInstantAndIsAllowed()
    {
        // Strange to ask for and coherent to answer. Both edges are inclusive, so the instant
        // itself is in it - which is the same convention as a point exactly on a box's edge.
        var filter = GlobeFilter.Create(Noon, Noon, PublicMediaFilter.Any);

        Assert.True(filter.Matches(Noon, null));
        Assert.False(filter.Matches(Noon.AddTicks(1), null));
        Assert.False(filter.Matches(Noon.AddTicks(-1), null));
    }

    [Fact]
    public void AMediaFilterOutsideTheEnumIsRefused()
    {
        // A client cannot send one - the model binder refuses an unknown name before this - but a
        // cast integer reaching the domain would otherwise fall through to the switch's default and
        // surface as an ArgumentOutOfRangeException from inside a query.
        Assert.Throws<DomainException>(() =>
            GlobeFilter.Create(null, null, (PublicMediaFilter)99));
    }

    [Fact]
    public void BothEdgesOfTheWindowAreInclusive()
    {
        // **Inclusive on both, as the box is on all four, and for the same reason.** A Moment on a
        // boundary is shown in both adjacent windows at worst and is never dropped. Half-open
        // windows tile exactly and lose a Moment whenever a client computes a boundary a tick out,
        // and a Moment missing from a map is invisible in a way a Moment shown twice is not.
        var filter = GlobeFilter.Create(Noon, Noon.AddHours(2), PublicMediaFilter.Any);

        Assert.True(filter.Matches(Noon, null));
        Assert.True(filter.Matches(Noon.AddHours(2), null));
        Assert.False(filter.Matches(Noon.AddTicks(-1), null));
        Assert.False(filter.Matches(Noon.AddHours(2).AddTicks(1), null));
    }

    [Fact]
    public void AnOpenEndedWindowIsBoundedOnOneSideOnly()
    {
        var since = GlobeFilter.Create(Noon, null, PublicMediaFilter.Any);

        Assert.True(since.Matches(Noon.AddYears(5), null));
        Assert.False(since.Matches(Noon.AddSeconds(-1), null));

        var until = GlobeFilter.Create(null, Noon, PublicMediaFilter.Any);

        Assert.True(until.Matches(Noon.AddYears(-5), null));
        Assert.False(until.Matches(Noon.AddSeconds(1), null));
    }

    [Fact]
    public void TheWindowIsComparedAsAnInstantRatherThanAsAWallClockReading()
    {
        // Two readings of the same instant in different offsets are the same instant, and
        // DateTimeOffset comparison says so. Worth pinning because a client in Dhaka sends +06:00
        // and the stored capture time came from whatever offset the device was in - a comparison
        // that ignored the offset would move every window by hours per time zone.
        var filter = GlobeFilter.Create(
            new DateTimeOffset(2026, 12, 14, 18, 0, 0, TimeSpan.FromHours(6)),
            null,
            PublicMediaFilter.Any);

        Assert.True(filter.Matches(Noon, null));
        Assert.False(filter.Matches(Noon.AddSeconds(-1), null));
    }

    [Fact]
    public void EachMediaFilterAdmitsExactlyWhatItsNameSays()
    {
        static (bool None, bool Photo, bool Video) Admits(PublicMediaFilter media)
        {
            var filter = GlobeFilter.Create(null, null, media);

            return (
                filter.Matches(Noon, null),
                filter.Matches(Noon, MomentMediaKind.Photo),
                filter.Matches(Noon, MomentMediaKind.Video));
        }

        Assert.Equal((true, true, true), Admits(PublicMediaFilter.Any));
        Assert.Equal((false, true, true), Admits(PublicMediaFilter.WithMedia));
        Assert.Equal((false, true, false), Admits(PublicMediaFilter.Photos));
        Assert.Equal((false, false, true), Admits(PublicMediaFilter.Videos));
        Assert.Equal((true, false, false), Admits(PublicMediaFilter.TextOnly));
    }

    [Fact]
    public void TheFiveMediaFiltersPartitionTheMomentsTwice()
    {
        // Two partitions rather than five arbitrary options, which is what makes the set complete:
        // WithMedia and TextOnly cover everything exactly once, and Photos and Videos split the
        // first of those exactly once. A sixth member would have to break one of those, which is
        // the question this test asks of whoever adds it.
        var kinds = new MomentMediaKind?[] { null, MomentMediaKind.Photo, MomentMediaKind.Video };

        foreach (var kind in kinds)
        {
            var withMedia = GlobeFilter.Create(null, null, PublicMediaFilter.WithMedia)
                .Matches(Noon, kind);

            var textOnly = GlobeFilter.Create(null, null, PublicMediaFilter.TextOnly)
                .Matches(Noon, kind);

            Assert.NotEqual(withMedia, textOnly);

            var photos = GlobeFilter.Create(null, null, PublicMediaFilter.Photos)
                .Matches(Noon, kind);

            var videos = GlobeFilter.Create(null, null, PublicMediaFilter.Videos)
                .Matches(Noon, kind);

            Assert.Equal(withMedia, photos ^ videos);
        }
    }

    [Fact]
    public void TheWindowAndTheMediaFilterBothHaveToBeSatisfied()
    {
        // And rather than Or, asserted because the store builds them as separate Where clauses and
        // a future rewrite into one expression is where this would quietly become an Or.
        var filter = GlobeFilter.Create(Noon, Noon.AddHours(1), PublicMediaFilter.Photos);

        Assert.True(filter.Matches(Noon.AddMinutes(30), MomentMediaKind.Photo));
        Assert.False(filter.Matches(Noon.AddMinutes(30), MomentMediaKind.Video));
        Assert.False(filter.Matches(Noon.AddDays(1), MomentMediaKind.Photo));
    }

    [Fact]
    public void NothingOnTheFilterIsACoordinate()
    {
        // **The absence that is the whole privacy argument for this type**, asserted the way the
        // public contract's absences are. A box is a question about a position and so has to be
        // tested against the published point; a filter is not, and the day somebody adds a radius,
        // a centre or a distance here, it becomes one - and this fails.
        var names = typeof(GlobeFilter)
            .GetProperties()
            .Select(property => property.Name)
            .ToList();

        Assert.Equal(["CapturedAfter", "CapturedBefore", "Media", "IsUnfiltered"], names);

        foreach (var forbidden in new[] { "Lat", "Lon", "Radius", "Near", "Distance", "User" })
        {
            Assert.DoesNotContain(
                names,
                name => name.Contains(forbidden, StringComparison.OrdinalIgnoreCase));
        }
    }
}
