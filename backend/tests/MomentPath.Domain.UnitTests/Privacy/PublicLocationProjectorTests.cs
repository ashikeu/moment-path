using MomentPath.Domain.Common;
using MomentPath.Domain.Privacy;
using MomentPath.Domain.Tracking;

namespace MomentPath.Domain.UnitTests.Privacy;

/// <summary>
/// Tests for the point Globe is allowed to show (A-02).
/// </summary>
/// <remarks>
/// <para>
/// <strong>The test to read first is the averaging one</strong>, because it is the only one that
/// would have caught the design as originally written. Everything else here - the radius, the
/// determinism, the validation - passes just as happily when the offset is keyed on the Moment
/// instead of the place, and that version leaks a home address to anybody who publishes enough
/// Moments from it.
/// </para>
/// <para>
/// The geometry is asserted against <see cref="Geo.DistanceMeters"/> rather than against the
/// arithmetic used to produce it, so a bug in the metres-per-degree conversion cannot agree with
/// itself.
/// </para>
/// </remarks>
public sealed class PublicLocationProjectorTests
{
    /// <summary>Dhaka, the coordinate the rest of the Moment suite uses.</summary>
    private const double Latitude = 23.8103;

    private const double Longitude = 90.4125;

    private static readonly byte[] Secret = Enumerable.Range(0, 32)
        .Select(index => (byte)(index * 7))
        .ToArray();

    private static readonly byte[] OtherSecret = Enumerable.Range(0, 32)
        .Select(index => (byte)(index * 11))
        .ToArray();

    /// <summary>The centre of the privacy cell <see cref="Latitude"/> falls in.</summary>
    /// <remarks>
    /// The point is offset from here rather than from the place (D-84), so every assertion about
    /// *direction* has to be measured from here too. Measured from the place, the offsets look
    /// biased by however far the place sits from its cell's centre - which is a real property of
    /// the arrangement and not a flaw in the derivation.
    /// </remarks>
    private const double CellCentreLatitude =
        (5952 + 0.5) * PublicLocationProjector.PrivacyCellDegrees;

    private const double CellCentreLongitude =
        (22603 + 0.5) * PublicLocationProjector.PrivacyCellDegrees;

    private static PublicCoordinate Project(
        Guid userId,
        double latitude = Latitude,
        double longitude = Longitude,
        byte[]? secret = null) =>
        PublicLocationProjector.Project(secret ?? Secret, userId, latitude, longitude);

    private static double ErrorMeters(PublicCoordinate published, double latitude, double longitude) =>
        Geo.DistanceMeters(latitude, longitude, published.Latitude, published.Longitude);

    [Fact]
    public void ManyMomentsAtOnePlacePublishOneUnchangingPoint()
    {
        // **This is the whole privacy argument.** The design as specified keyed the offset on the
        // Moment, which gives every Moment at one place its own independent offset around the same
        // true point - and the mean of n independent offsets converges on that point. Twenty
        // Moments at home would have located it to about 220 m, and Globe's clustering would have
        // computed that mean on the observer's behalf.
        //
        // Keyed on the place, a thousand Moments publish one point. There is nothing to average.
        var place = Guid.CreateVersion7();

        var published = Enumerable.Range(0, 1_000)
            .Select(_ => Project(place))
            .Distinct()
            .ToList();

        Assert.Single(published);
    }

    [Fact]
    public void TwoUsersAtOnePlaceDoNotShareAPoint()
    {
        // The flip side: if every user were offset identically, the published map would be the true
        // map translated, and one known place would uncover every other. It also keeps this surface
        // from cross-linking two people who capture at the same cafe.
        //
        // **This test used to be about two places rather than two users**, and under D-84 that
        // assertion is false by design: two places of one user in one cell publish one point. The
        // concern it was written for is unchanged, so it now asserts the thing that still carries
        // it.
        var first = Project(Guid.CreateVersion7());
        var second = Project(Guid.CreateVersion7());

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void TwoPlacesOfOneUserInOneCellPublishOnePoint()
    {
        // **The protection D-84 added, and the reason the key stopped being the anchor.** Keyed on
        // the place, a user's home, cafe and gym were three independent offsets around one cluster,
        // and the mean of n independent offsets converges on its centre as roughly the radius over
        // the square root of n - about 500 m for four places, which is a neighbourhood. Collapsed
        // to one point, there is nothing to average, exactly as there is nothing to average across
        // Moments at a single place.
        var user = Guid.CreateVersion7();

        // Three coordinates a few hundred metres apart, all inside one cell of 0.004 degrees.
        var home = Project(user, Latitude, Longitude);
        var cafe = Project(user, Latitude + 0.0008, Longitude + 0.0005);
        var gym = Project(user, Latitude - 0.0005, Longitude + 0.0012);

        Assert.Equal(home, cafe);
        Assert.Equal(home, gym);
    }

    [Fact]
    public void TwoPlacesOfOneUserInDifferentCellsDoNotSharePoint()
    {
        // The limit of the protection, asserted so that it is not mistaken for a global shared
        // offset: cells are independent of one another, so the published map is not the true map
        // translated. It is also the uneven edge D-84 records as a cost - two places either side of
        // a boundary are protected separately however close together they are.
        var user = Guid.CreateVersion7();

        var here = Project(user, Latitude, Longitude);
        var farther = Project(user, Latitude + 0.02, Longitude + 0.02);

        Assert.NotEqual(here, farther);
    }

    [Fact]
    public void ThePointStaysInsideTheStatedErrorFromEveryCornerOfItsCell()
    {
        // **The bound is a claim about every place the cell covers, not about its centre.** The
        // published point can be a kilometre from the centre and a place can be in a corner, so the
        // circle drawn on both maps has to carry both terms - which is why MaxPublishedErrorMeters
        // grew from 1,080 m to about 1,395 m when cells arrived. A circle smaller than the real
        // error is a map that lies about itself.
        var user = Guid.CreateVersion7();
        const double cell = PublicLocationProjector.PrivacyCellDegrees;

        // The cell's four corners, nudged inside so each still belongs to this cell.
        var south = 5952 * cell;
        var west = 22603 * cell;
        const double inside = 1e-9;

        foreach (var (latitude, longitude) in new[]
                 {
                     (south + inside, west + inside),
                     (south + inside, west + cell - inside),
                     (south + cell - inside, west + inside),
                     (south + cell - inside, west + cell - inside),
                 })
        {
            var published = Project(user, latitude, longitude);

            Assert.InRange(
                ErrorMeters(published, latitude, longitude),
                0,
                PublicLocationProjector.MaxPublishedErrorMeters);
        }
    }

    [Fact]
    public void ThePublishedPointStaysWithinTheStatedError()
    {
        foreach (var _ in Enumerable.Range(0, 2_000))
        {
            var published = Project(Guid.CreateVersion7());

            Assert.True(
                ErrorMeters(published, Latitude, Longitude) <=
                    PublicLocationProjector.MaxPublishedErrorMeters,
                $"Published {ErrorMeters(published, Latitude, Longitude):F0} m away.");
        }
    }

    [Fact]
    public void ThePublishedPointIsNotHuddledAroundTheTruth()
    {
        // The square root in the radius is the easiest thing in this file to leave out, and leaving
        // it out is not a visible failure: every point is still inside the radius, every test above
        // still passes, and the published point is quietly a far better estimate of the truth than
        // it is supposed to be. Uniform over a disc puts a quarter of the points inside half the
        // radius; scaling the radius linearly puts half of them there.
        var samples = Enumerable.Range(0, 4_000)
            .Select(_ => ErrorMeters(Project(Guid.CreateVersion7()), Latitude, Longitude))
            .ToList();

        var withinHalf = samples.Count(error => error <= PublicLocationProjector.OffsetRadiusMeters / 2);
        var fraction = withinHalf / (double)samples.Count;

        Assert.InRange(fraction, 0.20, 0.31);

        // And the median sits near the radius over root two, for the same reason.
        samples.Sort();

        var median = samples[samples.Count / 2];

        Assert.InRange(median, 600, 810);
    }

    [Fact]
    public void TheOffsetGoesInEveryDirection()
    {
        // A derivation that correlated the angle with the distance - both read from the same bytes
        // - would still scatter points at plausible distances while leaving whole bearings empty.
        var place = Enumerable.Range(0, 2_000).Select(_ => Guid.CreateVersion7()).ToList();

        // Against the cell's centre, which is what the offset is applied to. Against the place's
        // own coordinate this reads 0.61 north, because this place sits 33 m north of its cell
        // centre - the first thing D-84's change broke, and a true statement about the new design
        // rather than a bug in it.
        var north = place.Count(id => Project(id).Latitude > CellCentreLatitude);
        var east = place.Count(id => Project(id).Longitude > CellCentreLongitude);

        Assert.InRange(north / (double)place.Count, 0.42, 0.58);
        Assert.InRange(east / (double)place.Count, 0.42, 0.58);
    }

    [Fact]
    public void ADifferentSecretPublishesADifferentPoint()
    {
        // What makes it an offset rather than a formula. If this held for any key, publishing the
        // algorithm would publish the true locations.
        var place = Guid.CreateVersion7();

        Assert.NotEqual(Project(place), Project(place, secret: OtherSecret));
    }

    [Fact]
    public void ThePublishedPointIsRoundedToPublishablePrecision()
    {
        var published = Project(Guid.CreateVersion7());

        // Publishing a kilometre-approximate point to six decimal places would state a precision
        // the value does not have.
        Assert.Equal(
            Math.Round(published.Latitude, PublicCoordinate.DecimalPlaces),
            published.Latitude);

        Assert.Equal(
            Math.Round(published.Longitude, PublicCoordinate.DecimalPlaces),
            published.Longitude);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(23.8103, 90.4125)]
    [InlineData(-33.8688, 151.2093)]
    [InlineData(64.1466, -21.9426)]
    [InlineData(-54.8019, -68.3030)]
    public void TheRadiusHoldsAtEveryLatitudeItIsUsedAt(double latitude, double longitude)
    {
        // Degrees of longitude shrink with latitude, so a conversion that ignored it would publish
        // points kilometres out in Reykjavik while passing at the equator.
        foreach (var _ in Enumerable.Range(0, 500))
        {
            var published = Project(Guid.CreateVersion7(), latitude, longitude);

            Assert.True(
                ErrorMeters(published, latitude, longitude) <=
                    PublicLocationProjector.MaxPublishedErrorMeters,
                $"At {latitude}: published {ErrorMeters(published, latitude, longitude):F0} m away.");
        }
    }

    [Fact]
    public void APlaceBesideTheAntimeridianPublishesAValidLongitude()
    {
        // Wrapped rather than clamped: a point just east of the line offset further east is just
        // west of it. Clamping would pin published points to the line and put unrelated Moments in
        // the same place.
        foreach (var _ in Enumerable.Range(0, 500))
        {
            var published = Project(Guid.CreateVersion7(), -16.5, 179.995);

            Assert.True(Geo.IsValidLongitude(published.Longitude));
            Assert.True(
                ErrorMeters(published, -16.5, 179.995) <=
                    PublicLocationProjector.MaxPublishedErrorMeters);
        }
    }

    [Theory]
    [InlineData(89.9, 0)]
    [InlineData(-89.9, 0)]
    [InlineData(90, 12)]
    [InlineData(-90, 12)]
    public void APlaceAtAPolePublishesSomethingOnTheEarth(double latitude, double longitude)
    {
        // Nobody captures a Moment here. It is handled because the conversion divides by the cosine
        // of the latitude, and an unclamped divide produces an infinity that fails a validity check
        // a long way from where it was created.
        var published = Project(Guid.CreateVersion7(), latitude, longitude);

        Assert.True(Geo.IsValidLatitude(published.Latitude));
        Assert.True(Geo.IsValidLongitude(published.Longitude));
    }

    [Fact]
    public void AShortSecretIsRefused()
    {
        // A short key does not fail loudly the way a short signing key fails a handshake. It
        // quietly produces offsets somebody could search for.
        var shortSecret = new byte[PublicLocationProjector.MinimumSecretBytes - 1];

        Assert.Throws<DomainException>(() =>
            PublicLocationProjector.Project(
                shortSecret,
                Guid.CreateVersion7(),
                Latitude,
                Longitude));
    }

    [Fact]
    public void APlaceWithNoIdentityIsRefused()
    {
        // An empty identifier would key every such place to the same offset.
        Assert.Throws<DomainException>(() =>
            PublicLocationProjector.Project(Secret, Guid.Empty, Latitude, Longitude));
    }

    [Theory]
    [InlineData(91, 0)]
    [InlineData(-91, 0)]
    [InlineData(0, 181)]
    [InlineData(0, -181)]
    [InlineData(double.NaN, 0)]
    public void ACoordinateThatIsNotOnTheEarthIsRefused(double latitude, double longitude)
    {
        Assert.Throws<DomainException>(() =>
            PublicLocationProjector.Project(
                Secret,
                Guid.CreateVersion7(),
                latitude,
                longitude));
    }
}
