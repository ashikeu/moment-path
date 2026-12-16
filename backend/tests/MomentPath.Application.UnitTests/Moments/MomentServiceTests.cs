using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using MomentPath.Application.Moments;
using MomentPath.Application.Privacy;
using MomentPath.Domain.Moments;

namespace MomentPath.Application.UnitTests.Moments;

/// <summary>
/// A rewarded-ad entitlement a test can turn on, standing in for a provider nobody has chosen.
/// </summary>
/// <remarks>
/// It counts what it was asked, because the order in which the service consumes an entitlement is
/// a rule in its own right: an ad must never be spent on an upload that is then refused.
/// </remarks>
internal sealed class FakeAdEntitlement : IRewardedAdEntitlement
{
    public bool HasEntitlement { get; set; }

    public int ConsumeCallCount { get; private set; }

    public Task<bool> TryConsumeAsync(
        Guid userId,
        Guid locationId,
        CancellationToken cancellationToken)
    {
        ConsumeCallCount++;

        if (!HasEntitlement)
        {
            return Task.FromResult(false);
        }

        // One verified ad pays for one upload.
        HasEntitlement = false;

        return Task.FromResult(true);
    }
}

/// <summary>
/// Moment capture, editing and deletion.
/// </summary>
/// <remarks>
/// These tests are mostly about what happens the second time, and about what is left behind when
/// something is refused. The allowance gates a paid entitlement, so the sequences that matter are
/// the ones a plausible implementation gets wrong while looking right: a retried upload spending
/// the allowance twice, a refused upload leaving its bytes on disk, an ad spent on a file that was
/// then rejected, and a user editing a Moment from somewhere else.
/// </remarks>
public sealed class MomentServiceTests
{
    private static readonly DateTimeOffset ServerNow = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset CapturedAt = new(2026, 12, 11, 9, 55, 0, TimeSpan.Zero);

    /// <summary>Dhaka, which is where every fixture in this project is.</summary>
    private const double Latitude = 23.8103;
    private const double Longitude = 90.4125;

    private const double GoodAccuracy = 8;

    private const string Caption = "A quiet afternoon.";

    private readonly FakeMomentStore _store = new();
    private readonly FakeMediaStore _media = new();
    private readonly FakeAdEntitlement _ads = new();
    private readonly FakeTimeProvider _time = new(ServerNow);
    private readonly Guid _userId = Guid.CreateVersion7();

    /// <summary>
    /// A real publisher on a throwaway key, because the fake would prove nothing.
    /// </summary>
    /// <remarks>
    /// The publisher holds a key and calls the domain; faking it would leave the tests unable to
    /// say whether a place ends up with a point, which is the only thing worth asserting about it
    /// here. The key is thirty-two bytes of nothing, which the validator would accept and no
    /// deployment would ever have.
    /// </remarks>
    private static readonly PublicLocationPublisher Publisher = new(
        Options.Create(new PublicLocationOptions
        {
            Secret = Convert.ToBase64String(new byte[32]),
        }));

    private MomentService CreateService() =>
        new(_store, _media, _ads, Publisher, _time, NullLogger<MomentService>.Instance);

    private static MediaUpload Photo(int bytes = 64) =>
        new("image/jpeg", new MemoryStream(new byte[bytes]));

    private static MediaUpload Video(int bytes = 128) =>
        new("video/mp4", new MemoryStream(new byte[bytes]));

    /// <summary>A valid capture. Text by default, because a Moment with nothing in it is refused.</summary>
    private static CaptureMomentRequest Request(
        string clientMomentId = "moment-1",
        string? text = Caption,
        MediaUpload? media = null,
        double latitude = Latitude,
        double longitude = Longitude,
        DateTimeOffset? capturedAt = null,
        MomentVisibility visibility = MomentVisibility.OnlyMe,
        bool placeNeverPublic = false) =>
        new(
            clientMomentId,
            capturedAt ?? CapturedAt,
            latitude,
            longitude,
            GoodAccuracy,
            IsMocked: false,
            visibility,
            text,
            media,
            placeNeverPublic);

    private static DeviceFix Here() => new(Latitude, Longitude, GoodAccuracy);

    /// <summary>A fix <paramref name="metres"/> due north, which is one constant rather than a cosine.</summary>
    private static DeviceFix North(double metres) =>
        new(Latitude + metres / 111_320d, Longitude, GoodAccuracy);

    private async Task<Moment> ArrangeAsync(
        string clientMomentId = "moment-1",
        string? text = Caption,
        MediaUpload? media = null)
    {
        var result = await CreateService().CaptureAsync(
            _userId,
            Request(clientMomentId, text, media),
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Message);

        return result.Value!.Moment;
    }

    // ---- Capture ----

    [Fact]
    public async Task Capture_StoresATextMomentAndAnAnchorForIt()
    {
        var result = await CreateService().CaptureAsync(
            _userId,
            Request(text: "Chai at the corner."),
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.True(result.Value!.WasCreated);
        Assert.Equal("Chai at the corner.", result.Value.Moment.Text);
        Assert.Single(_store.Moments);
        Assert.Single(_store.Locations);

        // A text Moment is outside the media allowance entirely (D-52), so nothing was charged.
        Assert.Equal(0, _store.Locations[0].FreeUploadsUsed);
        Assert.Equal(0, _store.Locations[0].StoredMediaCount);
        Assert.Empty(_media.Stored);
    }

    [Fact]
    public async Task Capture_ChargesAPhotoToTheAnchorAndStoresItsBytes()
    {
        var result = await CreateService().CaptureAsync(
            _userId,
            Request(media: Photo(100)),
            CancellationToken.None);

        Assert.True(result.Succeeded);

        var moment = result.Value!.Moment;

        Assert.Equal(MediaUploadVerdict.Free, moment.Media!.UploadTier);
        Assert.Equal(100, moment.Media.ByteSize);
        Assert.Equal(1, _store.Locations[0].FreeUploadsUsed);
        Assert.Equal(1, _store.Locations[0].StoredMediaCount);
        Assert.Single(_media.Stored);
    }

    [Fact]
    public async Task Capture_CarriesTheOrientationTheStoreRescuedOntoTheRow()
    {
        _media.NextOrientation = MediaOrientation.Rotate90;

        var result = await CreateService().CaptureAsync(
            _userId,
            Request(media: Photo()),
            CancellationToken.None);

        // The hand-off this tier is responsible for. The store reads the orientation out of the
        // EXIF it is about to destroy (M-06); if it stops here, the bytes are clean and every
        // portrait photograph is shown on its side, which reads as a camera bug rather than a
        // dropped field.
        Assert.Equal(MediaOrientation.Rotate90, result.Value!.Moment.Media!.Orientation);
    }

    [Fact]
    public async Task SetMedia_CarriesTheReplacementsOwnOrientation()
    {
        var service = CreateService();

        _media.NextOrientation = MediaOrientation.Rotate90;

        await service.CaptureAsync(
            _userId,
            Request("moment-1", media: Photo()),
            CancellationToken.None);

        _media.NextOrientation = MediaOrientation.Rotate180;

        var replaced = await service.SetMediaAsync(
            _userId,
            "moment-1",
            Photo(),
            new DeviceFix(Latitude, Longitude, 8),
            CancellationToken.None);

        // A swapped photograph was taken with the phone held however it was held this time, so the
        // orientation follows the new file rather than the row it displaced.
        Assert.Equal(MediaOrientation.Rotate180, replaced.Value!.Media!.Orientation);
    }

    [Fact]
    public async Task Capture_ReadsTheByteCountFromTheStreamRatherThanTheRequest()
    {
        // The size that counts is the one counted while writing. A client's header is a claim.
        var result = await CreateService().CaptureAsync(
            _userId,
            Request(media: Photo(4_096)),
            CancellationToken.None);

        Assert.Equal(4_096, result.Value!.Moment.Media!.ByteSize);
    }

    [Fact]
    public async Task Capture_OfTheSameIdentifierTwiceStoresOneMomentAndChargesOnce()
    {
        var service = CreateService();

        var first = await service.CaptureAsync(
            _userId,
            Request(media: Photo()),
            CancellationToken.None);

        var retry = await service.CaptureAsync(
            _userId,
            Request(media: Photo()),
            CancellationToken.None);

        Assert.True(first.Value!.WasCreated);

        // The retry resolves to the Moment the first attempt created. It is reported as a success,
        // because a device that cannot tell a lost response from a lost request must be able to
        // stop retrying.
        Assert.False(retry.Value!.WasCreated);
        Assert.Equal(first.Value.Moment.Id, retry.Value.Moment.Id);
        Assert.Single(_store.Moments);
        Assert.Equal(1, _store.Locations[0].FreeUploadsUsed);

        // And the bytes it re-sent were not stored a second time.
        Assert.Single(_media.Stored);
    }

    [Fact]
    public async Task Capture_JoinsAnExistingAnchorWithinTheRadius()
    {
        var service = CreateService();

        await service.CaptureAsync(_userId, Request("moment-1", media: Photo()), CancellationToken.None);

        var nearby = North(60);

        var second = await service.CaptureAsync(
            _userId,
            Request(
                "moment-2",
                media: Photo(),
                latitude: nearby.Latitude,
                longitude: nearby.Longitude,
                capturedAt: CapturedAt.AddMinutes(5)),
            CancellationToken.None);

        Assert.True(second.Succeeded);

        // One anchor, two Moments, one shared allowance. A revisit is a new Moment at the same
        // place (D-49).
        Assert.Single(_store.Locations);
        Assert.Equal(2, _store.Moments.Count);
        Assert.Equal(2, _store.Locations[0].FreeUploadsUsed);
        Assert.Equal(0, _store.Locations[0].FreeUploadsRemaining);
    }

    [Fact]
    public async Task Capture_StartsAFreshAnchorBeyondTheRadius()
    {
        var service = CreateService();

        await service.CaptureAsync(_userId, Request("moment-1", media: Photo()), CancellationToken.None);

        var faraway = North(400);

        await service.CaptureAsync(
            _userId,
            Request(
                "moment-2",
                media: Photo(),
                latitude: faraway.Latitude,
                longitude: faraway.Longitude,
                capturedAt: CapturedAt.AddMinutes(5)),
            CancellationToken.None);

        Assert.Equal(2, _store.Locations.Count);
        Assert.All(_store.Locations, location => Assert.Equal(1, location.FreeUploadsUsed));
    }

    [Fact]
    public async Task Capture_SearchesNineCellsSoAnAnchorAcrossACellEdgeIsStillFound()
    {
        // The hybrid lookup from D-49: the grid narrows, the distance decides. A point near a cell
        // edge has neighbours in the next cell, and a search of its own cell alone would miss them
        // - silently creating a second anchor metres from the first, and silently handing out a
        // second free tier.
        var service = CreateService();

        // A latitude a hair below a cell boundary, with the second capture a hair above it.
        const double belowEdge = 23.809_99;
        const double aboveEdge = 23.810_01;

        await service.CaptureAsync(
            _userId,
            Request("moment-1", media: Photo(), latitude: belowEdge),
            CancellationToken.None);

        Assert.NotEqual(
            GeoGrid.CellKey(belowEdge, Longitude),
            GeoGrid.CellKey(aboveEdge, Longitude));

        await service.CaptureAsync(
            _userId,
            Request("moment-2", media: Photo(), latitude: aboveEdge, capturedAt: CapturedAt.AddMinutes(5)),
            CancellationToken.None);

        Assert.Equal(9, _store.LastCellQueryCount);
        Assert.Single(_store.Locations);
        Assert.Equal(2, _store.Locations[0].StoredMediaCount);
    }

    [Fact]
    public async Task Capture_NeverSeesAnotherUsersAnchor()
    {
        await CreateService().CaptureAsync(
            _userId,
            Request("moment-1", media: Photo()),
            CancellationToken.None);

        var someoneElse = Guid.CreateVersion7();

        await CreateService().CaptureAsync(
            someoneElse,
            Request("moment-2", media: Photo()),
            CancellationToken.None);

        // Two anchors at the same coordinates, one each. An allowance is per user and per place,
        // and a shared anchor would mean one user's photos filled another user's place.
        Assert.Equal(2, _store.Locations.Count);
        Assert.All(_store.Locations, location => Assert.Equal(1, location.StoredMediaCount));
    }

    [Fact]
    public async Task Capture_RefusesASecondMomentAtTheSamePlaceAndTheSameInstant()
    {
        var service = CreateService();

        await service.CaptureAsync(_userId, Request("moment-1"), CancellationToken.None);

        var duplicate = await service.CaptureAsync(
            _userId,
            Request("moment-2"),
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.DuplicateCapture, duplicate.FailureReason);
        Assert.Single(_store.Moments);
    }

    [Fact]
    public async Task Capture_AllowsASecondMomentAtTheSamePlaceASecondLater()
    {
        var service = CreateService();

        await service.CaptureAsync(_userId, Request("moment-1"), CancellationToken.None);

        var later = await service.CaptureAsync(
            _userId,
            Request("moment-2", capturedAt: CapturedAt.AddSeconds(1)),
            CancellationToken.None);

        Assert.True(later.Succeeded);
        Assert.Equal(2, _store.Moments.Count);
    }

    [Fact]
    public async Task Capture_RefusesAMomentCarryingNothing()
    {
        var result = await CreateService().CaptureAsync(
            _userId,
            Request(text: "   "),
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.InvalidRequest, result.FailureReason);
        Assert.Empty(_store.Moments);
    }

    [Fact]
    public async Task Capture_TreatsBlankTextOnAPhotoAsNoCaptionRatherThanAnError()
    {
        var result = await CreateService().CaptureAsync(
            _userId,
            Request(text: "", media: Photo()),
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.False(result.Value!.Moment.HasText);
    }

    [Theory]
    [InlineData("image/png")]
    [InlineData("image/svg+xml")]
    [InlineData("video/quicktime")]
    [InlineData("application/octet-stream")]
    [InlineData(null)]
    public async Task Capture_RefusesAnythingTheCameraDoesNotProduce(string? contentType)
    {
        var result = await CreateService().CaptureAsync(
            _userId,
            Request(media: new MediaUpload(contentType, new MemoryStream([1, 2, 3]))),
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.UnsupportedMediaType, result.FailureReason);

        // Refused before the stream was touched: nothing was written and nothing needed deleting.
        Assert.Empty(_media.Stored);
        Assert.Empty(_media.DeletedKeys);
    }

    [Fact]
    public async Task Capture_RefusesTextLongerThanTheLimit()
    {
        var result = await CreateService().CaptureAsync(
            _userId,
            Request(text: new string('a', MomentLimits.MaxTextGraphemes + 1)),
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.InvalidRequest, result.FailureReason);
    }

    [Fact]
    public async Task Capture_RefusesACaptureTimeFarAheadOfTheServer()
    {
        var result = await CreateService().CaptureAsync(
            _userId,
            Request(
                text: "From the future.",
                capturedAt: ServerNow.Add(MomentLimits.MaxCaptureClockSkewAhead).AddMinutes(1)),
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.InvalidRequest, result.FailureReason);
    }

    // ---- The allowance, end to end ----

    [Fact]
    public async Task TheAllowanceSequence_TwoFreeThenAdsThenACeiling()
    {
        var service = CreateService();

        for (var i = 1; i <= MomentLimits.FreeMediaUploadsPerLocation; i++)
        {
            var free = await service.CaptureAsync(
                _userId,
                Request($"moment-{i}", media: Photo(), capturedAt: CapturedAt.AddMinutes(i)),
                CancellationToken.None);

            Assert.Equal(MediaUploadVerdict.Free, free.Value!.Moment.Media!.UploadTier);
        }

        // The third needs an ad, and with no provider configured there is none to have.
        var refused = await service.CaptureAsync(
            _userId,
            Request("moment-3", media: Photo(), capturedAt: CapturedAt.AddMinutes(3)),
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.RewardedAdRequired, refused.FailureReason);

        // The two free photos are untouched, and the refused third left nothing behind.
        Assert.Equal(MomentLimits.FreeMediaUploadsPerLocation, _media.Stored.Count);
        Assert.Single(_media.DeletedKeys);

        // With one verified, it goes through and is recorded as the ad-gated tier.
        for (var i = 3; i <= MomentLimits.MaxStoredMediaPerLocation; i++)
        {
            _ads.HasEntitlement = true;

            var paid = await service.CaptureAsync(
                _userId,
                Request($"moment-{i}", media: Photo(), capturedAt: CapturedAt.AddMinutes(i)),
                CancellationToken.None);

            Assert.True(paid.Succeeded, paid.Message);
            Assert.Equal(MediaUploadVerdict.RequiresAd, paid.Value!.Moment.Media!.UploadTier);
        }

        // The sixth is refused, and an ad does not lift it.
        _ads.HasEntitlement = true;

        var ceiling = await service.CaptureAsync(
            _userId,
            Request("moment-6", media: Photo(), capturedAt: CapturedAt.AddMinutes(6)),
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.AtCapacity, ceiling.FailureReason);

        // The ad was not touched, because the ceiling is not something an ad can buy past.
        Assert.True(_ads.HasEntitlement);
        Assert.Equal(MomentLimits.MaxStoredMediaPerLocation, _store.Locations[0].StoredMediaCount);
    }

    [Fact]
    public async Task TheUserSequence_FillTheFreeTierDeleteOneAndTheNextUploadStillCostsAnAd()
    {
        // The sequence the user described in words, through the whole stack.
        var service = CreateService();

        await service.CaptureAsync(_userId, Request("moment-1", media: Photo()), CancellationToken.None);

        await service.CaptureAsync(
            _userId,
            Request("moment-2", media: Photo(), capturedAt: CapturedAt.AddMinutes(1)),
            CancellationToken.None);

        await service.DeleteAsync(_userId, "moment-1", CancellationToken.None);

        Assert.Equal(1, _store.Locations[0].StoredMediaCount);
        Assert.Equal(0, _store.Locations[0].FreeUploadsRemaining);

        var refused = await service.CaptureAsync(
            _userId,
            Request("moment-3", media: Photo(), capturedAt: CapturedAt.AddMinutes(2)),
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.RewardedAdRequired, refused.FailureReason);

        _ads.HasEntitlement = true;

        var accepted = await service.CaptureAsync(
            _userId,
            Request("moment-4", media: Photo(), capturedAt: CapturedAt.AddMinutes(3)),
            CancellationToken.None);

        Assert.True(accepted.Succeeded);
        Assert.Equal(MediaUploadVerdict.RequiresAd, accepted.Value!.Moment.Media!.UploadTier);
    }

    [Fact]
    public async Task TextIsNeverChargedEvenAtTheCeiling()
    {
        var service = CreateService();

        for (var i = 1; i <= MomentLimits.MaxStoredMediaPerLocation; i++)
        {
            _ads.HasEntitlement = true;

            await service.CaptureAsync(
                _userId,
                Request($"photo-{i}", media: Photo(), capturedAt: CapturedAt.AddMinutes(i)),
                CancellationToken.None);
        }

        // D-49: a user whose five slots are spent can still record text there for ever.
        var text = await service.CaptureAsync(
            _userId,
            Request("text-1", text: "Still here.", capturedAt: CapturedAt.AddHours(1)),
            CancellationToken.None);

        Assert.True(text.Succeeded, text.Message);
    }

    [Fact]
    public async Task AnAdIsNeverSpentOnAFileThatIsThenRefused()
    {
        // The ordering rule: the bytes are written and measured before the ad is taken, so a video
        // refused for running long does not cost somebody the ad they sat through.
        var service = CreateService();

        for (var i = 1; i <= MomentLimits.FreeMediaUploadsPerLocation; i++)
        {
            await service.CaptureAsync(
                _userId,
                Request($"moment-{i}", media: Photo(), capturedAt: CapturedAt.AddMinutes(i)),
                CancellationToken.None);
        }

        _ads.HasEntitlement = true;
        _media.NextVideoDuration = MomentLimits.MaxVideoDuration + TimeSpan.FromSeconds(5);

        var result = await service.CaptureAsync(
            _userId,
            Request("moment-3", media: Video(), capturedAt: CapturedAt.AddMinutes(3)),
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.VideoTooLong, result.FailureReason);
        Assert.True(_ads.HasEntitlement);
        Assert.Equal(0, _ads.ConsumeCallCount);

        // And the oversized video is not on disk: only the two free photos are.
        Assert.Equal(MomentLimits.FreeMediaUploadsPerLocation, _media.Stored.Count);
        Assert.Single(_media.DeletedKeys);
    }

    [Fact]
    public async Task AVideoWhoseLengthCannotBeReadIsRefusedRatherThanStored()
    {
        _media.NextVideoDuration = null;

        var result = await CreateService().CaptureAsync(
            _userId,
            Request(media: Video()),
            CancellationToken.None);

        // A video nobody could measure cannot be held to the 15-second limit, so it is refused.
        Assert.Equal(MomentFailureReason.MediaUnreadable, result.FailureReason);
        Assert.Empty(_media.Stored);
        Assert.Empty(_store.Moments);
    }

    [Fact]
    public async Task AVideoInsideTheLimitKeepsTheDurationTheServerMeasured()
    {
        _media.NextVideoDuration = TimeSpan.FromSeconds(14.5);

        var result = await CreateService().CaptureAsync(
            _userId,
            Request(media: Video()),
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(TimeSpan.FromSeconds(14.5), result.Value!.Moment.Media!.Duration);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFileTheStoreRefusesLeavesNoMomentBehind(bool tooLarge)
    {
        _media.FailNextSaveAsTooLarge = tooLarge;
        _media.FailNextSaveAsUnreadable = !tooLarge;

        var result = await CreateService().CaptureAsync(
            _userId,
            Request(media: Photo()),
            CancellationToken.None);

        Assert.Equal(
            tooLarge ? MomentFailureReason.MediaTooLarge : MomentFailureReason.MediaUnreadable,
            result.FailureReason);

        Assert.Empty(_store.Moments);
        Assert.Empty(_media.Stored);

        // Nothing to clean up: the store is required to leave nothing behind when it refuses.
        Assert.Empty(_media.DeletedKeys);
    }

    [Fact]
    public async Task ARefusedUploadDoesNotChargeTheAllowance()
    {
        var service = CreateService();

        _media.FailNextSaveAsTooLarge = true;

        await service.CaptureAsync(_userId, Request(media: Photo()), CancellationToken.None);

        var allowance = await service.GetAllowanceAsync(
            _userId,
            Latitude,
            Longitude,
            CancellationToken.None);

        // No anchor was created either, because nothing was stored at that place.
        Assert.Equal(MomentAllowance.Untouched, allowance.Value);
    }

    [Fact]
    public async Task AConcurrentWriteIsReportedAsRetryableAndTakesItsBytesWithIt()
    {
        _store.FailNextSaveWithDuplicate = true;

        var result = await CreateService().CaptureAsync(
            _userId,
            Request(media: Photo()),
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.ConcurrentWrite, result.FailureReason);

        // The row did not land, so the bytes it would have pointed at are removed.
        Assert.Empty(_media.Stored);
        Assert.Single(_media.DeletedKeys);
    }

    // ---- The allowance preview ----

    [Fact]
    public async Task Allowance_AtAPlaceNothingHasHappenedAtIsTheWholeAllowance()
    {
        var result = await CreateService().GetAllowanceAsync(
            _userId,
            Latitude,
            Longitude,
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Null(result.Value!.LocationId);
        Assert.Equal(MediaUploadVerdict.Free, result.Value.NextUpload);
        Assert.Equal(MomentLimits.FreeMediaUploadsPerLocation, result.Value.FreeUploadsRemaining);
        Assert.Equal(MomentLimits.MaxStoredMediaPerLocation, result.Value.CapacityRemaining);
    }

    [Fact]
    public async Task Allowance_AtAFullPlaceSaysNoMoreUploadsButStillOffersASwap()
    {
        var service = CreateService();

        for (var i = 1; i <= MomentLimits.MaxStoredMediaPerLocation; i++)
        {
            _ads.HasEntitlement = true;

            await service.CaptureAsync(
                _userId,
                Request($"moment-{i}", media: Photo(), capturedAt: CapturedAt.AddMinutes(i)),
                CancellationToken.None);
        }

        var result = await service.GetAllowanceAsync(
            _userId,
            Latitude,
            Longitude,
            CancellationToken.None);

        // The distinction a single verdict would have lost: full, but not stuck.
        Assert.Equal(MediaUploadVerdict.AtCapacity, result.Value!.NextUpload);
        Assert.Equal(MediaUploadVerdict.RequiresAd, result.Value.NextReplacement);
        Assert.Equal(0, result.Value.CapacityRemaining);
    }

    [Fact]
    public async Task Allowance_RefusesAnImpossibleCoordinate()
    {
        var result = await CreateService().GetAllowanceAsync(
            _userId,
            95,
            Longitude,
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.InvalidRequest, result.FailureReason);
    }

    // ---- Editing, and D-52 ----

    [Fact]
    public async Task EditText_WorksWhileTheUserIsStillThere()
    {
        await ArrangeAsync();

        var result = await CreateService().EditTextAsync(
            _userId,
            "moment-1",
            "Better words.",
            Here(),
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("Better words.", result.Value!.Text);
    }

    [Fact]
    public async Task EditText_IsRefusedOnceTheUserHasLeft()
    {
        await ArrangeAsync();

        var result = await CreateService().EditTextAsync(
            _userId,
            "moment-1",
            "Rewritten later.",
            North(500),
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.OutsideMomentRadius, result.FailureReason);
        Assert.Equal(Caption, _store.Moments[0].Text);
    }

    [Fact]
    public async Task EditText_IsRefusedWhenTheAppCannotSayWhereTheUserIs()
    {
        await ArrangeAsync();

        // The honest default from D-52: an edit permitted on a missing fix is an edit permitted
        // anywhere.
        var result = await CreateService().EditTextAsync(
            _userId,
            "moment-1",
            "Rewritten from nowhere.",
            null,
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.CurrentLocationUnknown, result.FailureReason);
    }

    [Fact]
    public async Task EditText_IsRefusedWhenTheFixIsTooVagueToSettleIt()
    {
        await ArrangeAsync();

        var result = await CreateService().EditTextAsync(
            _userId,
            "moment-1",
            "Rewritten.",
            new DeviceFix(Latitude, Longitude, 500),
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.CurrentLocationUnknown, result.FailureReason);
    }

    [Fact]
    public async Task EditText_OnSomebodyElsesMomentIsNotFound()
    {
        await ArrangeAsync();

        var result = await CreateService().EditTextAsync(
            Guid.CreateVersion7(),
            "moment-1",
            "Not mine.",
            Here(),
            CancellationToken.None);

        // Not "forbidden": the query is scoped by owner, so another user's Moment does not exist
        // as far as this call is concerned.
        Assert.Equal(MomentFailureReason.MomentNotFound, result.FailureReason);
    }

    [Fact]
    public async Task RemoveText_WorksFromAnywhere()
    {
        await ArrangeAsync(media: Photo());

        var result = await CreateService().RemoveTextAsync(
            _userId,
            "moment-1",
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.False(result.Value!.HasText);
    }

    [Fact]
    public async Task RemoveText_RefusesToEmptyATextOnlyMoment()
    {
        await ArrangeAsync();

        var result = await CreateService().RemoveTextAsync(
            _userId,
            "moment-1",
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.InvalidRequest, result.FailureReason);
        Assert.Contains("Delete the Moment instead", result.Message!, StringComparison.Ordinal);
    }

    // ---- Swapping media ----

    [Fact]
    public async Task SetMedia_AddsAPhotoToATextMomentAndChargesForIt()
    {
        await ArrangeAsync();

        var result = await CreateService().SetMediaAsync(
            _userId,
            "moment-1",
            Photo(),
            Here(),
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Message);
        Assert.True(result.Value!.HasMedia);
        Assert.Equal(1, _store.Locations[0].StoredMediaCount);
        Assert.Equal(1, _store.Locations[0].FreeUploadsUsed);
    }

    [Fact]
    public async Task SetMedia_SwapsAPhotoAndDeletesTheOldBytesAfterTheRowIsCommitted()
    {
        await ArrangeAsync(media: Photo());

        var oldKey = _store.Moments[0].Media!.StorageKey;

        var result = await CreateService().SetMediaAsync(
            _userId,
            "moment-1",
            Photo(),
            Here(),
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Message);
        Assert.NotEqual(oldKey, result.Value!.Media!.StorageKey);
        Assert.Contains(oldKey, _media.DeletedKeys);
        Assert.Single(_media.Stored);

        // A swap gives a slot back before it takes one, so the stored count does not move - and
        // the free tier is still spent, because an upload happened.
        Assert.Equal(1, _store.Locations[0].StoredMediaCount);
        Assert.Equal(2, _store.Locations[0].FreeUploadsUsed);
    }

    [Fact]
    public async Task SetMedia_CanSwapAtTheCeiling()
    {
        var service = CreateService();

        for (var i = 1; i <= MomentLimits.MaxStoredMediaPerLocation; i++)
        {
            _ads.HasEntitlement = true;

            await service.CaptureAsync(
                _userId,
                Request($"moment-{i}", media: Photo(), capturedAt: CapturedAt.AddMinutes(i)),
                CancellationToken.None);
        }

        _ads.HasEntitlement = true;

        var result = await service.SetMediaAsync(
            _userId,
            "moment-1",
            Photo(),
            Here(),
            CancellationToken.None);

        // The case a single verdict gets wrong: a full place can still be edited.
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(MomentLimits.MaxStoredMediaPerLocation, _store.Locations[0].StoredMediaCount);
    }

    [Fact]
    public async Task SetMedia_IsRefusedOnceTheUserHasLeftAndWritesNothing()
    {
        await ArrangeAsync(media: Photo());

        var result = await CreateService().SetMediaAsync(
            _userId,
            "moment-1",
            Photo(),
            North(500),
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.OutsideMomentRadius, result.FailureReason);

        // Refused before the upload was read, so the user's bandwidth was not spent discovering
        // a rule that could have been applied first.
        Assert.Single(_media.Stored);
        Assert.Empty(_media.DeletedKeys);
    }

    [Fact]
    public async Task SetMedia_WithoutAnAdIsRefusedAndTakesItsBytesWithIt()
    {
        var service = CreateService();

        await service.CaptureAsync(_userId, Request("moment-1", media: Photo()), CancellationToken.None);

        await service.CaptureAsync(
            _userId,
            Request("moment-2", media: Photo(), capturedAt: CapturedAt.AddMinutes(1)),
            CancellationToken.None);

        var result = await service.SetMediaAsync(
            _userId,
            "moment-1",
            Photo(),
            Here(),
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.RewardedAdRequired, result.FailureReason);
        Assert.Equal(2, _media.Stored.Count);
        Assert.Single(_media.DeletedKeys);
    }

    // ---- Removing media and deleting ----

    [Fact]
    public async Task RemoveMedia_FreesASlotWithoutRefundingTheFreeTier()
    {
        await ArrangeAsync(media: Photo());

        var key = _store.Moments[0].Media!.StorageKey;

        var result = await CreateService().RemoveMediaAsync(
            _userId,
            "moment-1",
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Message);
        Assert.False(result.Value!.HasMedia);
        Assert.Contains(key, _media.DeletedKeys);
        Assert.Equal(0, _store.Locations[0].StoredMediaCount);
        Assert.Equal(1, _store.Locations[0].FreeUploadsUsed);
    }

    [Fact]
    public async Task RemoveMedia_RefusesToEmptyAPhotoOnlyMoment()
    {
        await ArrangeAsync(text: null, media: Photo());

        var result = await CreateService().RemoveMediaAsync(
            _userId,
            "moment-1",
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.InvalidRequest, result.FailureReason);

        // And nothing was deleted on the way to refusing.
        Assert.Single(_media.Stored);
        Assert.Equal(1, _store.Locations[0].StoredMediaCount);
    }

    [Fact]
    public async Task Delete_RemovesTheMomentItsBytesAndItsStoredSlot()
    {
        await ArrangeAsync(media: Photo());

        var key = _store.Moments[0].Media!.StorageKey;

        var result = await CreateService().DeleteAsync(
            _userId,
            "moment-1",
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Empty(_store.Moments);
        Assert.Empty(_media.Stored);
        Assert.Contains(key, _media.DeletedKeys);
        Assert.Equal(0, _store.Locations[0].StoredMediaCount);

        // The anchor stays, and so does its spent free tier. That is what makes "first free limit
        // then ads" hold however often the user returns.
        Assert.Single(_store.Locations);
        Assert.Equal(1, _store.Locations[0].FreeUploadsUsed);
    }

    [Fact]
    public async Task Delete_WorksFromAnywhereAndOnATextOnlyMoment()
    {
        await ArrangeAsync();

        var result = await CreateService().DeleteAsync(
            _userId,
            "moment-1",
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Empty(_store.Moments);
    }

    [Fact]
    public async Task Delete_OfSomethingAlreadyGoneIsReportedAsNotFound()
    {
        var result = await CreateService().DeleteAsync(
            _userId,
            "moment-1",
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.MomentNotFound, result.FailureReason);
    }

    [Fact]
    public async Task Delete_SurvivesStorageRefusingToDeleteTheFile()
    {
        await ArrangeAsync(media: Photo());

        _media.FailDeletes = true;

        var result = await CreateService().DeleteAsync(
            _userId,
            "moment-1",
            CancellationToken.None);

        // The user asked for the Moment to be gone, and it is. A file nobody points at is a
        // tidy-up problem, not a reason to tell them the deletion failed.
        Assert.True(result.Succeeded);
        Assert.Empty(_store.Moments);
    }

    // ---- Visibility, reading and serving ----

    [Fact]
    public async Task ChangeVisibility_WorksAfterTheUserHasLeft()
    {
        await ArrangeAsync();

        var result = await CreateService().ChangeVisibilityAsync(
            _userId,
            "moment-1",
            MomentVisibility.Public,
            CancellationToken.None);

        // I-34, implemented as a reading: the rule freezes the record, not the privacy control.
        Assert.True(result.Succeeded);
        Assert.Equal(MomentVisibility.Public, result.Value!.Visibility);
    }

    [Fact]
    public async Task List_ReturnsTheOwnersMomentsNewestCaptureFirst()
    {
        var service = CreateService();

        await service.CaptureAsync(_userId, Request("moment-1"), CancellationToken.None);

        await service.CaptureAsync(
            _userId,
            Request("moment-2", capturedAt: CapturedAt.AddHours(2)),
            CancellationToken.None);

        await service.CaptureAsync(
            Guid.CreateVersion7(),
            Request("someone-else"),
            CancellationToken.None);

        var moments = await service.ListAsync(_userId, null, null, CancellationToken.None);

        Assert.Equal(2, moments.Count);
        Assert.Equal("moment-2", moments[0].ClientMomentId);
    }

    [Fact]
    public async Task List_WithAWindowTheWrongWayRoundReturnsNothing()
    {
        await ArrangeAsync();

        var moments = await CreateService().ListAsync(
            _userId,
            new MomentListFilter(ServerNow, ServerNow.AddDays(-1)),
            null,
            CancellationToken.None);

        Assert.Empty(moments);
    }

    [Fact]
    public async Task List_ClampsAnAbsurdLimit()
    {
        await ArrangeAsync();

        var moments = await CreateService().ListAsync(
            _userId,
            null,
            int.MaxValue,
            CancellationToken.None);

        Assert.Single(moments);
    }

    [Fact]
    public async Task OpenMedia_ServesTheBytesWithTheContentTypeTheKindImplies()
    {
        await ArrangeAsync(media: Photo(32));

        var result = await CreateService().OpenMediaAsync(
            _userId,
            "moment-1",
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("image/jpeg", result.Value!.ContentType);
        Assert.Equal(32, result.Value.ByteSize);

        await using var content = result.Value.Content;
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, CancellationToken.None);

        Assert.Equal(32, buffer.Length);
    }

    [Fact]
    public async Task OpenMedia_OfAnotherUsersMomentIsNotFound()
    {
        await ArrangeAsync(media: Photo());

        var result = await CreateService().OpenMediaAsync(
            Guid.CreateVersion7(),
            "moment-1",
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.MomentNotFound, result.FailureReason);
    }

    [Fact]
    public async Task OpenMedia_OfATextMomentIsNotFound()
    {
        await ArrangeAsync();

        var result = await CreateService().OpenMediaAsync(
            _userId,
            "moment-1",
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.MomentNotFound, result.FailureReason);
    }

    [Fact]
    public async Task OpenMedia_ReportsMissingBytesHonestlyRatherThanCrashing()
    {
        await ArrangeAsync(media: Photo());

        _media.ReportEverythingMissing = true;

        var result = await CreateService().OpenMediaAsync(
            _userId,
            "moment-1",
            CancellationToken.None);

        Assert.Equal(MomentFailureReason.MomentNotFound, result.FailureReason);
    }
    [Fact]
    public async Task Capture_OfAPublicMomentGivesThePlaceItsApproximatedPoint()
    {
        var result = await CreateService().CaptureAsync(
            _userId,
            Request(visibility: MomentVisibility.Public),
            CancellationToken.None);

        Assert.True(result.Succeeded);

        var place = Assert.Single(_store.Locations);

        Assert.True(place.HasPublicLocation);

        // Approximated, never the real coordinate. The rest of the geometry is the projector's
        // business (D-72); what matters here is that the two are not the same number.
        Assert.NotEqual(Latitude, place.PublicLatitude);
        Assert.NotEqual(Longitude, place.PublicLongitude);
    }

    [Fact]
    public async Task Capture_OfAPrivateMomentLeavesThePlaceWithNoPublicPoint()
    {
        // The whole reason the column is nullable. A place that has only ever been private leaves
        // no approximated trace at all, rather than one that exists and happens not to be read.
        await ArrangeAsync();

        Assert.False(Assert.Single(_store.Locations).HasPublicLocation);
    }

    [Fact]
    public async Task Capture_OfASecondPublicMomentAtOnePlaceReusesTheSamePoint()
    {
        // **This is D-72 as the service sees it.** Two Moments, one place, one point - because a
        // second point would be a second sample of the same truth, and the mean of enough samples
        // is the truth.
        var service = CreateService();

        await service.CaptureAsync(
            _userId,
            Request("moment-1", visibility: MomentVisibility.Public),
            CancellationToken.None);

        var first = Assert.Single(_store.Locations);
        var point = (first.PublicLatitude, first.PublicLongitude);

        await service.CaptureAsync(
            _userId,
            Request("moment-2", capturedAt: CapturedAt.AddMinutes(5), visibility: MomentVisibility.Public),
            CancellationToken.None);

        var place = Assert.Single(_store.Locations);

        Assert.Equal(point, (place.PublicLatitude, place.PublicLongitude));
    }

    [Fact]
    public async Task ChangeVisibility_ToPublicGivesThePlaceItsPoint()
    {
        // The commonest way a place first becomes public: captured privately, opened up later.
        var moment = await ArrangeAsync();

        Assert.False(Assert.Single(_store.Locations).HasPublicLocation);

        var result = await CreateService().ChangeVisibilityAsync(
            _userId,
            moment.ClientMomentId,
            MomentVisibility.Public,
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.True(Assert.Single(_store.Locations).HasPublicLocation);
    }

    [Fact]
    public async Task ChangeVisibility_BackToPrivateKeepsThePointItAlreadyPublished()
    {
        // **Forgetting the point is the one operation that would reintroduce the averaging.** If
        // going private cleared it, the next publish would compute a second offset around the same
        // place, and two samples of a disc narrow the truth to where two discs overlap. So the
        // column means "has published at least once, ever" - weaker than it looks, and the only
        // meaning that is safe. Globe's query is driven by public Moments, never by this column.
        var moment = await ArrangeAsync();
        var service = CreateService();

        await service.ChangeVisibilityAsync(
            _userId,
            moment.ClientMomentId,
            MomentVisibility.Public,
            CancellationToken.None);

        var published = Assert.Single(_store.Locations).PublicLatitude;

        await service.ChangeVisibilityAsync(
            _userId,
            moment.ClientMomentId,
            MomentVisibility.OnlyMe,
            CancellationToken.None);

        var place = Assert.Single(_store.Locations);

        Assert.True(place.HasPublicLocation);
        Assert.Equal(published, place.PublicLatitude);
    }

    [Fact]
    public async Task ChangeVisibility_ToEarthMateDoesNotPublishAPoint()
    {
        // Three privacy levels (S-01), and only one of them is a public surface. An approximated
        // point exists for Globe; sharing with mates is a different mechanism and will carry
        // different coordinates (A-01).
        var moment = await ArrangeAsync();

        await CreateService().ChangeVisibilityAsync(
            _userId,
            moment.ClientMomentId,
            MomentVisibility.EarthMate,
            CancellationToken.None);

        Assert.False(Assert.Single(_store.Locations).HasPublicLocation);
    }

    // ---- Never-public places (D-84, option B) ----

    [Fact]
    public async Task MarkingAPlaceNeverPublicRefusesTheVisibilityDoor()
    {
        var moment = await ArrangeAsync();
        var service = CreateService();

        await service.SetPlaceNeverPublicAsync(
            _userId,
            moment.ClientMomentId,
            neverPublic: true,
            CancellationToken.None);

        var result = await service.ChangeVisibilityAsync(
            _userId,
            moment.ClientMomentId,
            MomentVisibility.Public,
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(MomentFailureReason.PlaceIsNeverPublic, result.FailureReason);

        // **The Moment was not touched and the place did not publish.** The order inside the
        // service is load, refuse, change, publish - checking after the visibility had been set
        // would leave a Moment stored as public with no point behind it, which is the one state
        // A-02 forbids.
        Assert.Equal(
            MomentVisibility.OnlyMe,
            _store.Moments.Single(stored => stored.ClientMomentId == moment.ClientMomentId)
                .Visibility);

        Assert.False(Assert.Single(_store.Locations).HasPublicLocation);
    }

    [Fact]
    public async Task MarkingAPlaceNeverPublicRefusesTheCaptureDoor()
    {
        var first = await ArrangeAsync();
        var service = CreateService();

        await service.SetPlaceNeverPublicAsync(
            _userId,
            first.ClientMomentId,
            neverPublic: true,
            CancellationToken.None);

        var result = await service.CaptureAsync(
            _userId,
            Request(
                "moment-2",
                media: Photo(),
                capturedAt: CapturedAt.AddMinutes(5),
                visibility: MomentVisibility.Public),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(MomentFailureReason.PlaceIsNeverPublic, result.FailureReason);

        // **Refused before a byte was written and before the allowance was touched.** The check
        // sits before ChargeAndStoreAsync precisely so that a refusal leaves nothing behind: one
        // free upload spent on a Moment that does not exist would be unrecoverable, because the
        // free tier never falls.
        Assert.Empty(_media.Stored);
        Assert.Equal(0, Assert.Single(_store.Locations).FreeUploadsUsed);
    }

    [Fact]
    public async Task MarkingAPlaceMakesEveryMomentTherePrivate()
    {
        var service = CreateService();

        // Three Moments at one place, two of them public - which is the state a user reaches for
        // this control in.
        var first = await ArrangeAsync("moment-1");

        await service.CaptureAsync(
            _userId,
            Request("moment-2", capturedAt: CapturedAt.AddMinutes(5)),
            CancellationToken.None);

        await service.CaptureAsync(
            _userId,
            Request("moment-3", capturedAt: CapturedAt.AddMinutes(9)),
            CancellationToken.None);

        foreach (var id in new[] { "moment-1", "moment-2" })
        {
            await service.ChangeVisibilityAsync(
                _userId,
                id,
                MomentVisibility.Public,
                CancellationToken.None);
        }

        var publishedPoint = Assert.Single(_store.Locations).PublicLatitude;

        var result = await service.SetPlaceNeverPublicAsync(
            _userId,
            first.ClientMomentId,
            neverPublic: true,
            CancellationToken.None);

        Assert.True(result.Succeeded);

        // **The half of the operation the user can see.** A flag that only governed future
        // publishes would leave this place exactly where it was on Globe, which is not what the
        // person asking for it wants. OnlyMe rather than EarthMate, because stepping down to a
        // sharing tier nobody chose would be the server answering a question it was not asked.
        Assert.All(
            _store.Moments,
            stored => Assert.Equal(MomentVisibility.OnlyMe, stored.Visibility));

        var place = Assert.Single(_store.Locations);

        Assert.True(place.IsNeverPublic);

        // **And the point survives, because it must** (D-73). Globe stops drawing the place because
        // nothing public stands at it, not because the coordinate was forgotten - forgetting it
        // would let a later publish take a second sample of the same truth.
        Assert.Equal(publishedPoint, place.PublicLatitude);
    }

    [Fact]
    public async Task WithdrawingTheMarkPublishesNothingByItself()
    {
        var moment = await ArrangeAsync();
        var service = CreateService();

        await service.SetPlaceNeverPublicAsync(
            _userId,
            moment.ClientMomentId,
            neverPublic: true,
            CancellationToken.None);

        var result = await service.SetPlaceNeverPublicAsync(
            _userId,
            moment.ClientMomentId,
            neverPublic: false,
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.False(Assert.Single(_store.Locations).IsNeverPublic);

        // Withdrawing removes a refusal; it does not make anything public, and it does not restore
        // a visibility the marking took away. Restoring would mean storing what a user used to
        // share, for a convenience nobody asked for.
        Assert.Equal(MomentVisibility.OnlyMe, Assert.Single(_store.Moments).Visibility);
        Assert.False(Assert.Single(_store.Locations).HasPublicLocation);

        // And the door it was blocking is open again.
        var published = await service.ChangeVisibilityAsync(
            _userId,
            moment.ClientMomentId,
            MomentVisibility.Public,
            CancellationToken.None);

        Assert.True(published.Succeeded);
        Assert.True(Assert.Single(_store.Locations).HasPublicLocation);
    }

    [Fact]
    public async Task CapturingCanMarkANewPlaceThatHasNoRowToAddressYet()
    {
        // **The case option B was approved for.** A first capture at home: there is no Moment to
        // address a dedicated call with until this one is stored, so the flag rides on the capture
        // form or the control cannot exist at the one moment the user is standing at the place.
        var result = await CreateService().CaptureAsync(
            _userId,
            Request(placeNeverPublic: true),
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.True(Assert.Single(_store.Locations).IsNeverPublic);
    }

    [Fact]
    public async Task CapturingPubliclyAtAPlaceItAlsoMarksIsRefusedAsAContradiction()
    {
        var result = await CreateService().CaptureAsync(
            _userId,
            Request(media: Photo(), visibility: MomentVisibility.Public, placeNeverPublic: true),
            CancellationToken.None);

        // Neither field is applied. Resolving the contradiction either way would be the server
        // deciding something the user did not: honouring the visibility publishes a place they
        // asked to keep off Globe, and honouring the flag stores a Moment they marked public as
        // private.
        Assert.False(result.Succeeded);
        Assert.Equal(MomentFailureReason.InvalidRequest, result.FailureReason);

        Assert.Empty(_store.Moments);
        Assert.Empty(_store.Locations);
        Assert.Empty(_media.Stored);
    }

    [Fact]
    public async Task CapturingAtAMarkedPlaceIsAllowedWhileItIsNotPublic()
    {
        var first = await ArrangeAsync();
        var service = CreateService();

        await service.SetPlaceNeverPublicAsync(
            _userId,
            first.ClientMomentId,
            neverPublic: true,
            CancellationToken.None);

        var result = await service.CaptureAsync(
            _userId,
            Request("moment-2", media: Photo(), capturedAt: CapturedAt.AddMinutes(5)),
            CancellationToken.None);

        // The flag refuses publishing, not capturing. A user who keeps their home off Globe still
        // records Moments there - that is the whole point of a private journal - and a control that
        // stopped them would be a different feature nobody asked for.
        Assert.True(result.Succeeded);
        Assert.Equal(MomentVisibility.OnlyMe, result.Value!.Moment.Visibility);
    }

    [Fact]
    public async Task MarkingAPlaceOfSomebodyElsesIsReportedAsNotFound()
    {
        var moment = await ArrangeAsync();

        var result = await CreateService().SetPlaceNeverPublicAsync(
            Guid.CreateVersion7(),
            moment.ClientMomentId,
            neverPublic: true,
            CancellationToken.None);

        // Not-found rather than forbidden, like every other route here: a Moment belonging to
        // another account must be indistinguishable from one that does not exist, or this becomes
        // a way to discover that an identifier is in use.
        Assert.False(result.Succeeded);
        Assert.Equal(MomentFailureReason.MomentNotFound, result.FailureReason);
        Assert.False(Assert.Single(_store.Locations).IsNeverPublic);
    }
}
