using MomentPath.Domain.Common;
using MomentPath.Domain.Moments;

namespace MomentPath.Domain.UnitTests.Moments;

/// <summary>
/// Tests for the Moment aggregate.
/// </summary>
/// <remarks>
/// Two rules carry most of the weight here, and both are the user's rather than ours: a Moment
/// never carries nothing, and a Moment may be edited only while the user is still at its place
/// (D-52). The second is tested at the radius itself, from the inside and the outside, and with a
/// fix too vague to settle the question - because a rule enforced only against users whose phones
/// know where they are is not enforced.
/// </remarks>
public sealed class MomentTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    private static readonly Guid UserId = Guid.CreateVersion7();

    private static readonly Guid LocationId = Guid.CreateVersion7();

    /// <summary>Dhaka, which is where every fixture in this project is.</summary>
    private const double Latitude = 23.8103;
    private const double Longitude = 90.4125;

    /// <summary>A fix good enough to settle a 100 m question.</summary>
    private const double GoodAccuracy = 8;

    private static MomentText Text(string value = "A quiet afternoon by the lake.") =>
        MomentText.Create(value);

    private static MomentMediaDraft Photo(
        string key = "2026/12/moment/a.jpg",
        MediaOrientation orientation = MediaOrientation.Normal) =>
        new(MomentMediaKind.Photo, key, 1_024, null, MediaUploadVerdict.Free, orientation);

    private static MomentMediaDraft Video(string key = "2026/12/moment/a.mp4") =>
        new(
            MomentMediaKind.Video,
            key,
            4_096,
            TimeSpan.FromSeconds(12),
            MediaUploadVerdict.RequiresAd,
            MediaOrientation.Normal);

    private static Moment Create(
        MomentText? text = null,
        MomentMediaDraft? media = null,
        MomentVisibility visibility = MomentVisibility.OnlyMe,
        DateTimeOffset? capturedAt = null) =>
        Moment.Create(
            UserId,
            LocationId,
            "moment-1",
            capturedAt ?? Now,
            Latitude,
            Longitude,
            GoodAccuracy,
            isMocked: false,
            visibility,
            text,
            media,
            Now);

    private static Moment WithTextOnly() => Create(text: Text());

    private static Moment WithPhotoOnly() => Create(media: Photo());

    private static Moment WithBoth() => Create(text: Text(), media: Photo());

    /// <summary>
    /// A coordinate <paramref name="metres"/> due north of the capture point.
    /// </summary>
    /// <remarks>
    /// Due north so the conversion is one constant instead of a cosine: a degree of latitude is
    /// about 111,320 m everywhere.
    /// </remarks>
    private static (double Latitude, double Longitude) North(double metres) =>
        (Latitude + metres / 111_320d, Longitude);

    [Fact]
    public void Create_KeepsBothTimestampsSeparately()
    {
        var capturedAt = Now.AddMinutes(-40);

        var moment = Create(text: Text(), capturedAt: capturedAt);

        // M-05: the device's time is what the product claims to record, and the server's is what
        // can be trusted. Collapsing them would make a late sync indistinguishable from a wrong
        // clock.
        Assert.Equal(capturedAt, moment.CapturedAt);
        Assert.Equal(Now, moment.ReceivedAt);
    }

    [Fact]
    public void Create_DefaultsToNothingStoredButTheText()
    {
        var moment = WithTextOnly();

        Assert.True(moment.HasText);
        Assert.False(moment.HasMedia);
        Assert.Equal(Text().Value, moment.Text);
        Assert.Equal(Text().GraphemeLength, moment.TextGraphemeLength);
    }

    [Fact]
    public void Create_BuildsTheAssetAgainstTheNewMomentsIdentity()
    {
        var moment = WithPhotoOnly();

        Assert.NotNull(moment.Media);
        Assert.Equal(moment.Id, moment.Media!.MomentId);
        Assert.Equal(MomentMediaKind.Photo, moment.Media.Kind);
        Assert.Equal("image/jpeg", moment.Media.ContentType);
        Assert.Null(moment.Media.Duration);
    }

    [Fact]
    public void Create_RefusesAMomentThatCarriesNothing()
    {
        // The invariant. A Moment with neither text nor media would be a row recording that
        // somebody stood somewhere.
        var exception = Assert.Throws<DomainException>(() => Create());

        Assert.Contains("must carry", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Create_AcceptsTextAndMediaTogether()
    {
        var moment = WithBoth();

        Assert.True(moment.HasText);
        Assert.True(moment.HasMedia);
    }

    [Fact]
    public void Create_RefusesACaptureTimeFurtherAheadThanTheSkewAllowance()
    {
        var tooFarAhead = Now.Add(MomentLimits.MaxCaptureClockSkewAhead).AddMinutes(1);

        Assert.Throws<DomainException>(() => Create(text: Text(), capturedAt: tooFarAhead));
    }

    [Fact]
    public void Create_AcceptsACaptureTimeInsideTheSkewAllowance()
    {
        // A device an hour fast is ordinary, and refusing its captures would lose real memories.
        var slightlyAhead = Now.AddHours(1);

        var moment = Create(text: Text(), capturedAt: slightlyAhead);

        Assert.Equal(slightlyAhead, moment.CapturedAt);
    }

    [Fact]
    public void Create_DefaultsNothingAboutVisibility()
    {
        // There is no default in the domain: the caller states it, and the API's default is the
        // most private option. A domain default would be a quiet publication decision.
        var moment = Create(text: Text(), visibility: MomentVisibility.Public);

        Assert.Equal(MomentVisibility.Public, moment.Visibility);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(-1)]
    public void Create_RefusesAVisibilityThatIsNotOneOfTheThree(int visibility)
    {
        Assert.Throws<DomainException>(() => Moment.Create(
            UserId,
            LocationId,
            "moment-1",
            Now,
            Latitude,
            Longitude,
            GoodAccuracy,
            isMocked: false,
            (MomentVisibility)visibility,
            Text(),
            null,
            Now));
    }

    [Fact]
    public void Create_RefusesAnIdentifierThatIsNotOneTheDeviceCouldHaveMade()
    {
        var exception = Assert.Throws<DomainException>(() => Moment.Create(
            UserId,
            LocationId,
            "../../etc/passwd",
            Now,
            Latitude,
            Longitude,
            GoodAccuracy,
            isMocked: false,
            MomentVisibility.OnlyMe,
            Text(),
            null,
            Now));

        Assert.Contains("letters, digits", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_RecordsAMockedFixRatherThanRefusingIt()
    {
        var moment = Moment.Create(
            UserId,
            LocationId,
            "moment-1",
            Now,
            Latitude,
            Longitude,
            GoodAccuracy,
            isMocked: true,
            MomentVisibility.OnlyMe,
            Text(),
            null,
            Now);

        // The raw tier's stance, for the same reason: the flag is evidence, and the allowance
        // rules are judged on fairness to honest users rather than as an anti-fraud boundary.
        Assert.True(moment.IsMocked);
    }

    [Theory]
    [InlineData(91)]
    [InlineData(-91)]
    public void Create_RefusesAnImpossibleCoordinate(double latitude)
    {
        Assert.Throws<DomainException>(() => Moment.Create(
            UserId,
            LocationId,
            "moment-1",
            Now,
            latitude,
            Longitude,
            GoodAccuracy,
            isMocked: false,
            MomentVisibility.OnlyMe,
            Text(),
            null,
            Now));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(-1)]
    public void Create_RefusesAnAccuracyThatIsNotAMeasurement(double accuracy)
    {
        Assert.Throws<DomainException>(() => Moment.Create(
            UserId,
            LocationId,
            "moment-1",
            Now,
            Latitude,
            Longitude,
            accuracy,
            isMocked: false,
            MomentVisibility.OnlyMe,
            Text(),
            null,
            Now));
    }

    // ---- D-52: editing is a function of being there ----

    [Fact]
    public void EvaluateEditLocation_PermitsAnEditAtTheCapturePoint()
    {
        Assert.Equal(
            MomentEditLocationVerdict.Permitted,
            WithTextOnly().EvaluateEditLocation(Latitude, Longitude, GoodAccuracy));
    }

    [Fact]
    public void EvaluateEditLocation_PermitsAnEditJustInsideTheRadius()
    {
        var (latitude, longitude) = North(MomentLimits.SameLocationRadiusMeters - 2);

        Assert.Equal(
            MomentEditLocationVerdict.Permitted,
            WithTextOnly().EvaluateEditLocation(latitude, longitude, GoodAccuracy));
    }

    [Fact]
    public void EvaluateEditLocation_FreezesTheMomentJustOutsideTheRadius()
    {
        var (latitude, longitude) = North(MomentLimits.SameLocationRadiusMeters + 2);

        Assert.Equal(
            MomentEditLocationVerdict.OutsideRadius,
            WithTextOnly().EvaluateEditLocation(latitude, longitude, GoodAccuracy));
    }

    [Fact]
    public void EvaluateEditLocation_RefusesAFixTooVagueToSettleTheQuestion()
    {
        // Standing exactly on the capture point, with a fix accurate to 400 m. The coordinates
        // say yes and they are worth nothing: that fix cannot place anybody inside a 100 m
        // circle, and accepting it would make the rule enforceable only against users whose
        // phones happen to know where they are.
        Assert.Equal(
            MomentEditLocationVerdict.FixTooInaccurate,
            WithTextOnly().EvaluateEditLocation(Latitude, Longitude, 400));
    }

    [Fact]
    public void EvaluateEditLocation_AcceptsAFixAsVagueAsTheRadiusItself()
    {
        // The boundary is inclusive: a fix accurate to exactly the radius is the worst fix that
        // can still mean something, and urban fixes sit near it.
        Assert.Equal(
            MomentEditLocationVerdict.Permitted,
            WithTextOnly().EvaluateEditLocation(
                Latitude,
                Longitude,
                MomentLimits.SameLocationRadiusMeters));
    }

    [Theory]
    [InlineData(200, 0, 8)]
    [InlineData(0, 0, double.NaN)]
    [InlineData(0, 0, -5)]
    public void EvaluateEditLocation_ReportsAnUnusableFixAsSuch(
        double latitude,
        double longitude,
        double accuracy)
    {
        Assert.Equal(
            MomentEditLocationVerdict.InvalidFix,
            WithTextOnly().EvaluateEditLocation(latitude, longitude, accuracy));
    }

    [Fact]
    public void EditText_RewritesTheTextWhileTheUserIsStillThere()
    {
        var moment = WithTextOnly();
        var later = Now.AddMinutes(3);

        moment.EditText(MomentText.Create("Corrected."), Latitude, Longitude, GoodAccuracy, later);

        Assert.Equal("Corrected.", moment.Text);
        Assert.Equal(later, moment.UpdatedAt);
    }

    [Fact]
    public void EditText_IsRefusedOnceTheUserHasWalkedAway()
    {
        var moment = WithTextOnly();
        var (latitude, longitude) = North(500);

        var exception = Assert.Throws<DomainException>(() => moment.EditText(
            MomentText.Create("Rewritten a year later."),
            latitude,
            longitude,
            GoodAccuracy,
            Now.AddYears(1)));

        Assert.Contains("left the place", exception.Message, StringComparison.Ordinal);
        Assert.Equal(Text().Value, moment.Text);
    }

    [Fact]
    public void EditText_IsRefusedWhenTheFixCannotPlaceTheUser()
    {
        var moment = WithTextOnly();

        var exception = Assert.Throws<DomainException>(() => moment.EditText(
            MomentText.Create("Corrected."),
            Latitude,
            Longitude,
            2_000,
            Now));

        Assert.Contains("not precise enough", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SetMedia_AddsAPhotoToATextMomentWhileTheUserIsThere()
    {
        var moment = WithTextOnly();

        var displaced = moment.SetMedia(Photo(), Latitude, Longitude, GoodAccuracy, Now);

        Assert.Null(displaced);
        Assert.True(moment.HasMedia);
    }

    [Fact]
    public void SetMedia_SwapsThePhotoAndHandsBackTheKeyToDelete()
    {
        var moment = Create(media: Photo("2026/12/moment/old.jpg"));
        var later = Now.AddMinutes(1);

        var displaced = moment.SetMedia(
            Photo("2026/12/moment/new.jpg"),
            Latitude,
            Longitude,
            GoodAccuracy,
            later);

        // The old bytes are named rather than deleted here, so they can outlive the commit: a
        // Moment pointing at a missing file is worse than a file nobody points at.
        Assert.Equal("2026/12/moment/old.jpg", displaced);
        Assert.Equal("2026/12/moment/new.jpg", moment.Media!.StorageKey);
        Assert.Equal(later, moment.Media.UpdatedAt);
        Assert.Equal(Now, moment.Media.StoredAt);
    }

    [Fact]
    public void SetMedia_CanSwapAPhotoForAVideo()
    {
        var moment = Create(media: Photo());

        moment.SetMedia(Video(), Latitude, Longitude, GoodAccuracy, Now);

        Assert.Equal(MomentMediaKind.Video, moment.Media!.Kind);
        Assert.Equal("video/mp4", moment.Media.ContentType);
        Assert.Equal(TimeSpan.FromSeconds(12), moment.Media.Duration);
    }

    [Fact]
    public void SetMedia_IsRefusedOnceTheUserHasWalkedAway()
    {
        var moment = Create(media: Photo("2026/12/moment/old.jpg"));
        var (latitude, longitude) = North(400);

        Assert.Throws<DomainException>(() => moment.SetMedia(
            Photo("2026/12/moment/new.jpg"),
            latitude,
            longitude,
            GoodAccuracy,
            Now));

        Assert.Equal("2026/12/moment/old.jpg", moment.Media!.StorageKey);
    }

    [Fact]
    public void RemoveMedia_WorksFromAnywhere()
    {
        var moment = WithBoth();
        var (latitude, longitude) = North(5_000);

        // Deliberately not location-checked. Deleting is not rewriting, and a user who regrets
        // something must be able to remove it from wherever they are.
        Assert.Equal(MomentEditLocationVerdict.OutsideRadius,
            moment.EvaluateEditLocation(latitude, longitude, GoodAccuracy));

        var removed = moment.RemoveMedia(Now.AddYears(1));

        Assert.Equal(Photo().StorageKey, removed);
        Assert.False(moment.HasMedia);
    }

    [Fact]
    public void RemoveText_WorksFromAnywhereToo()
    {
        var moment = WithBoth();

        moment.RemoveText(Now.AddYears(1));

        Assert.False(moment.HasText);
        Assert.Null(moment.Text);
        Assert.Equal(0, moment.TextGraphemeLength);
    }

    [Fact]
    public void RemoveMedia_RefusesToEmptyAMomentThatHasNothingElse()
    {
        var moment = WithPhotoOnly();

        var exception = Assert.Throws<DomainException>(() => moment.RemoveMedia(Now));

        // Removing the last thing in a Moment is deleting the Moment, and the user is told to do
        // that rather than being left with an empty row.
        Assert.Contains("Delete the Moment instead", exception.Message, StringComparison.Ordinal);
        Assert.True(moment.HasMedia);
    }

    [Fact]
    public void RemoveText_RefusesToEmptyAMomentThatHasNothingElse()
    {
        var moment = WithTextOnly();

        Assert.Throws<DomainException>(() => moment.RemoveText(Now));

        Assert.True(moment.HasText);
    }

    [Fact]
    public void RemoveMedia_RefusesWhenThereIsNoMedia()
    {
        Assert.Throws<DomainException>(() => WithTextOnly().RemoveMedia(Now));
    }

    [Fact]
    public void ChangeVisibility_IsAllowedAfterTheUserHasLeft()
    {
        var moment = Create(text: Text(), visibility: MomentVisibility.Public);
        var later = Now.AddYears(1);

        // I-34: a reading, not a stated rule. D-52 freezes the record - the text and the media -
        // so nobody can rewrite history. Unsharing is not rewriting, and a user who cannot
        // unshare from where they are is trapped with a published Moment.
        moment.ChangeVisibility(MomentVisibility.OnlyMe, later);

        Assert.Equal(MomentVisibility.OnlyMe, moment.Visibility);
        Assert.Equal(later, moment.UpdatedAt);
    }

    [Fact]
    public void ChangeVisibility_ToWhatItAlreadyIsChangesNothing()
    {
        var moment = WithTextOnly();

        moment.ChangeVisibility(MomentVisibility.OnlyMe, Now.AddYears(1));

        Assert.Equal(Now, moment.UpdatedAt);
    }

    [Fact]
    public void TheWholeUserSequence_CaptureCorrectWalkAwayThenDelete()
    {
        // The sequence D-52 describes, end to end, in the order a person would live it.
        var moment = WithBoth();

        moment.EditText(MomentText.Create("Better words."), Latitude, Longitude, GoodAccuracy, Now);
        moment.SetMedia(Photo("2026/12/moment/second.jpg"), Latitude, Longitude, GoodAccuracy, Now);

        var (latitude, longitude) = North(250);
        var tomorrow = Now.AddDays(1);

        Assert.Throws<DomainException>(() => moment.EditText(
            MomentText.Create("Different words entirely."),
            latitude,
            longitude,
            GoodAccuracy,
            tomorrow));

        Assert.Throws<DomainException>(() => moment.SetMedia(
            Photo("2026/12/moment/third.jpg"),
            latitude,
            longitude,
            GoodAccuracy,
            tomorrow));

        Assert.Equal("2026/12/moment/second.jpg", moment.RemoveMedia(tomorrow));
        Assert.Equal("Better words.", moment.Text);
    }
}
