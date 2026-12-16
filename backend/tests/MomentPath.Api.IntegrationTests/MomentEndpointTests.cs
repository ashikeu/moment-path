using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MomentPath.Application.Authentication;
using MomentPath.Contracts.Authentication;
using MomentPath.Contracts.Common;
using MomentPath.Contracts.Globe;
using MomentPath.Contracts.Moments;
using MomentPath.Domain.Moments;
using MomentPath.Domain.Privacy;
using MomentPath.Domain.Tracking;

namespace MomentPath.Api.IntegrationTests;

/// <summary>
/// Moment capture end to end: the real host, the real controller, the real service, the real EF
/// Core store against real SQL Server, and real files on a real disk.
/// </summary>
/// <remarks>
/// <para>
/// This is the suite where the allowance stops being arithmetic in a unit test and becomes rows
/// and files. The unit tests prove the rules; these prove that the rules survive HTTP, model
/// binding, multipart framing, a database with unique indexes, and a filesystem.
/// </para>
/// <para>
/// Every test signs in a fresh account, because the allowance is per user and per place: two tests
/// sharing an account would charge each other's uploads and fail in an order-dependent way that
/// would take an afternoon to understand.
/// </para>
/// </remarks>
[Collection(ApiIntegrationCollection.Name)]
public sealed class MomentEndpointTests(MomentPathApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static readonly DateTimeOffset CapturedAt =
        new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

    /// <summary>Dhaka, and a point a kilometre away, which is a different place by any reading.</summary>
    private const double Latitude = 23.8103;

    private const double Longitude = 90.4125;

    private const double FarLatitude = 23.8203;

    /// <summary>
    /// An empty corner of the Indian Ocean, for the one test that asks what Globe shows.
    /// </summary>
    /// <remarks>
    /// Every other fixture here captures at Dhaka, and this suite's database keeps its rows between
    /// runs. Globe answers with the newest hundred Moments in a box (D-76), so a box around Dhaka
    /// can be crowded with other tests' published places - and an assertion about whether one
    /// Moment is on the map would then be an assertion about capture order. Nobody publishes here.
    /// </remarks>
    private const double RemoteLatitude = -12.5;

    private const double RemoteLongitude = 71.25;

    private static string NewClientId() => $"id-{Guid.CreateVersion7():N}";

    private async Task<HttpClient> ArrangeSignedInClientAsync()
    {
        var idToken = $"stub-id-token-{Guid.CreateVersion7():N}";

        factory.GoogleVerifier.Accept(
            idToken,
            new VerifiedGoogleIdentity(
                $"test-subject-{Guid.CreateVersion7():N}",
                $"user-{Guid.CreateVersion7():N}@example.com",
                "Moment User",
                null));

        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/google",
            new GoogleSignInRequest { IdToken = idToken, DeviceLabel = "Integration Test" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var session = await response.Content.ReadFromJsonAsync<AuthSessionResponse>(JsonOptions);

        Assert.NotNull(session);

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", session.AccessToken);

        return client;
    }

    /// <summary>
    /// Builds the multipart body a capture is sent as.
    /// </summary>
    /// <remarks>
    /// The field names are the model's property names, bound case-insensitively, and the file part
    /// is named <c>media</c> because that is the controller's parameter name. Numbers are written
    /// with the invariant culture: a form value is text, and a server reading "23,8103" as a
    /// latitude would put this Moment in the wrong hemisphere's worth of wrong.
    /// </remarks>
    private static MultipartFormDataContent CaptureForm(
        string clientMomentId,
        DateTimeOffset capturedAt,
        double latitude = Latitude,
        double longitude = Longitude,
        double accuracy = 8,
        string visibility = "onlyMe",
        string? text = "A quiet afternoon.",
        byte[]? media = null,
        string mediaContentType = "image/jpeg",
        string mediaFileName = "photo.jpg",
        bool placeNeverPublic = false)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(clientMomentId), "clientMomentId" },
            { new StringContent(capturedAt.ToString("O", CultureInfo.InvariantCulture)), "capturedAt" },
            { new StringContent(latitude.ToString(CultureInfo.InvariantCulture)), "latitude" },
            { new StringContent(longitude.ToString(CultureInfo.InvariantCulture)), "longitude" },
            { new StringContent(accuracy.ToString(CultureInfo.InvariantCulture)), "accuracyMeters" },
            { new StringContent("false"), "isMocked" },
            { new StringContent(visibility), "visibility" },
        };

        if (placeNeverPublic)
        {
            // Added only when set, so that every other test in this suite still sends the form a
            // client sent before the field existed - which is the shape the server has to keep
            // accepting while old builds are in people's hands.
            form.Add(new StringContent("true"), "placeNeverPublic");
        }

        if (text is not null)
        {
            form.Add(new StringContent(text), "text");
        }

        if (media is not null)
        {
            var file = new ByteArrayContent(media);

            file.Headers.ContentType = new MediaTypeHeaderValue(mediaContentType);
            form.Add(file, "media", mediaFileName);
        }

        return form;
    }

    private static async Task<HttpResponseMessage> CaptureAsync(
        HttpClient client,
        string? clientMomentId = null,
        DateTimeOffset? capturedAt = null,
        double latitude = Latitude,
        string? text = "A quiet afternoon.",
        byte[]? media = null,
        string mediaContentType = "image/jpeg",
        string visibility = "onlyMe")
    {
        using var form = CaptureForm(
            clientMomentId ?? NewClientId(),
            capturedAt ?? CapturedAt,
            latitude: latitude,
            visibility: visibility,
            text: text,
            media: media,
            mediaContentType: mediaContentType);

        return await client.PostAsync("/api/v1/moments", form);
    }

    private static async Task<MomentResponse> CaptureSucceedsAsync(
        HttpClient client,
        string? clientMomentId = null,
        DateTimeOffset? capturedAt = null,
        double latitude = Latitude,
        string? text = "A quiet afternoon.",
        byte[]? media = null)
    {
        var response = await CaptureAsync(
            client,
            clientMomentId,
            capturedAt,
            latitude,
            text,
            media);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var moment = await response.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        Assert.NotNull(moment);

        return moment;
    }

    private static async Task<ApiErrorResponse> ErrorAsync(HttpResponseMessage response)
    {
        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions);

        Assert.NotNull(error);

        return error;
    }

    private static async Task<MomentAllowanceResponse> AllowanceAsync(
        HttpClient client,
        double latitude = Latitude)
    {
        var response = await client.GetAsync(
            $"/api/v1/moments/allowance?latitude={latitude.ToString(CultureInfo.InvariantCulture)}"
                + $"&longitude={Longitude.ToString(CultureInfo.InvariantCulture)}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var allowance = await response.Content
            .ReadFromJsonAsync<MomentAllowanceResponse>(JsonOptions);

        Assert.NotNull(allowance);

        return allowance;
    }

    private static DeviceFixPayload Fix(
        double latitude = Latitude,
        double longitude = Longitude,
        double accuracy = 8) =>
        new() { Latitude = latitude, Longitude = longitude, AccuracyMeters = accuracy };

    // ---------------------------------------------------------------- capture

    [Fact]
    public async Task Capture_StoresAMomentOfTextAlone()
    {
        var client = await ArrangeSignedInClientAsync();
        var id = NewClientId();

        var moment = await CaptureSucceedsAsync(client, id, text: "Rain on the tin roof.");

        Assert.Equal(id, moment.ClientMomentId);
        Assert.Equal("Rain on the tin roof.", moment.Text);
        Assert.Equal(21, moment.TextGraphemeLength);
        Assert.Null(moment.Media);
        Assert.Equal(MomentVisibilityDto.OnlyMe, moment.Visibility);

        // The device's instant is kept, and the server's receipt is a separate figure rather than
        // a substitution (M-05).
        Assert.Equal(CapturedAt, moment.CapturedAt);
        Assert.True(moment.ReceivedAt > CapturedAt);
    }

    [Fact]
    public async Task Capture_StoresAPhotoAndDescribesWhatWasStored()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, media: TestMedia.Jpeg(2_048));

        Assert.NotNull(moment.Media);
        Assert.Equal(MomentMediaKindDto.Photo, moment.Media.Kind);
        Assert.Equal("image/jpeg", moment.Media.ContentType);
        Assert.Equal(MediaUploadTierDto.Free, moment.Media.UploadTier);
        Assert.Null(moment.Media.DurationSeconds);

        // The server's own count of the bytes it wrote, not a number from the request.
        Assert.Equal(2_048, moment.Media.ByteSize);
    }

    [Fact]
    public async Task Capture_ReadsAVideosLengthFromTheFile()
    {
        var client = await ArrangeSignedInClientAsync();

        using var form = CaptureForm(
            NewClientId(),
            CapturedAt,
            media: TestMedia.Mp4(14.5),
            mediaContentType: "video/mp4",
            mediaFileName: "clip.mp4");

        var response = await client.PostAsync("/api/v1/moments", form);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var moment = await response.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        Assert.NotNull(moment?.Media);
        Assert.Equal(MomentMediaKindDto.Video, moment.Media.Kind);
        Assert.Equal(14.5, moment.Media.DurationSeconds!.Value, 3);
    }

    [Fact]
    public async Task Capture_RefusesAVideoLongerThanTheRuleAllows()
    {
        var client = await ArrangeSignedInClientAsync();

        using var form = CaptureForm(
            NewClientId(),
            CapturedAt,
            media: TestMedia.Mp4(60),
            mediaContentType: "video/mp4",
            mediaFileName: "clip.mp4");

        var response = await client.PostAsync("/api/v1/moments", form);

        // Refused on the length the server measured, not the one the client declared - there is no
        // field in the request to declare it in (M-03).
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.VideoTooLong, (await ErrorAsync(response)).Error.Code);

        // And the refusal did not spend a free upload.
        Assert.Equal(
            MomentLimits.FreeMediaUploadsPerLocation,
            (await AllowanceAsync(client)).FreeUploadsRemaining);
    }

    [Fact]
    public async Task Capture_RefusesAMomentCarryingNeitherTextNorAFile()
    {
        var client = await ArrangeSignedInClientAsync();

        var response = await CaptureAsync(client, text: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.ValidationFailed, (await ErrorAsync(response)).Error.Code);
    }

    [Fact]
    public async Task Capture_RefusesAFormatThisProductDoesNotAccept()
    {
        var client = await ArrangeSignedInClientAsync();

        var response = await CaptureAsync(
            client,
            media: TestMedia.Png(),
            mediaContentType: "image/png");

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal(ErrorCodes.UnsupportedMediaType, (await ErrorAsync(response)).Error.Code);
    }

    [Fact]
    public async Task Capture_RefusesBytesThatAreNotTheFormatTheyWereDeclaredAs()
    {
        var client = await ArrangeSignedInClientAsync();

        // A PNG wearing a JPEG's content type. The whitelist is satisfied and the bytes are not,
        // which is the whole reason the store looks at them.
        var response = await CaptureAsync(
            client,
            media: TestMedia.Png(),
            mediaContentType: "image/jpeg");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.MediaUnreadable, (await ErrorAsync(response)).Error.Code);
    }

    [Fact]
    public async Task Capture_IsIdempotentOnTheDeviceIdentifier()
    {
        var client = await ArrangeSignedInClientAsync();
        var id = NewClientId();

        var first = await CaptureSucceedsAsync(client, id, media: TestMedia.Jpeg(1_000));

        var repeat = await CaptureAsync(client, id, media: TestMedia.Jpeg(4_000));

        // 200 rather than 201, so a device whose response was lost learns which happened.
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);

        var resolved = await repeat.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        Assert.NotNull(resolved);
        Assert.Equal(first.ClientMomentId, resolved.ClientMomentId);

        // The retry's bytes were discarded rather than stored, and the free tier was charged once.
        Assert.Equal(1_000, resolved.Media!.ByteSize);
        Assert.Equal(1, (await AllowanceAsync(client)).StoredMediaCount);
    }

    [Fact]
    public async Task Capture_RefusesASecondDifferentMomentAtOnePlaceAtOneInstant()
    {
        var client = await ArrangeSignedInClientAsync();

        await CaptureSucceedsAsync(client);

        // A different device identifier, so not a retry: a second capture claiming to be a
        // different occasion at the same place at the same instant, which is not something that
        // happens (D-49).
        var response = await CaptureAsync(client);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(ErrorCodes.Conflict, (await ErrorAsync(response)).Error.Code);
    }

    [Fact]
    public async Task Capture_AcceptsASecondMomentAtTheSamePlaceAtAnotherTime()
    {
        var client = await ArrangeSignedInClientAsync();

        await CaptureSucceedsAsync(client);

        // A revisit is a new Moment at the same anchor, not an edit of the old one (D-49).
        var second = await CaptureSucceedsAsync(client, capturedAt: CapturedAt.AddHours(3));

        Assert.Equal(CapturedAt.AddHours(3), second.CapturedAt);

        var listed = await client.GetFromJsonAsync<MomentListResponse>(
            "/api/v1/moments",
            JsonOptions);

        Assert.NotNull(listed);
        Assert.Equal(2, listed.Moments.Count);

        // Newest capture first.
        Assert.Equal(CapturedAt.AddHours(3), listed.Moments[0].CapturedAt);
    }

    // -------------------------------------------------------------- allowance

    [Fact]
    public async Task Allowance_AtAPlaceNothingHasBeenCapturedAtIsWhole()
    {
        var client = await ArrangeSignedInClientAsync();

        var allowance = await AllowanceAsync(client);

        Assert.Null(allowance.LocationId);
        Assert.Equal(MediaUploadVerdictDto.Free, allowance.NextUpload);
        Assert.Equal(MomentLimits.FreeMediaUploadsPerLocation, allowance.FreeUploadsRemaining);
        Assert.Equal(0, allowance.StoredMediaCount);
        Assert.Equal(MomentLimits.SameLocationRadiusMeters, allowance.RadiusMeters);
    }

    [Fact]
    public async Task Allowance_TracksTheFreeTierBeingSpentAndThenRequiresAnAd()
    {
        var client = await ArrangeSignedInClientAsync();

        await CaptureSucceedsAsync(client, media: TestMedia.Jpeg());

        var afterOne = await AllowanceAsync(client);

        Assert.NotNull(afterOne.LocationId);
        Assert.Equal(MediaUploadVerdictDto.Free, afterOne.NextUpload);
        Assert.Equal(1, afterOne.FreeUploadsRemaining);
        Assert.Equal(1, afterOne.StoredMediaCount);

        await CaptureSucceedsAsync(
            client,
            capturedAt: CapturedAt.AddMinutes(5),
            media: TestMedia.Jpeg());

        var afterTwo = await AllowanceAsync(client);

        Assert.Equal(MediaUploadVerdictDto.RequiresAd, afterTwo.NextUpload);
        Assert.Equal(0, afterTwo.FreeUploadsRemaining);
        Assert.Equal(2, afterTwo.StoredMediaCount);

        // The same anchor throughout, which is what makes it one allowance.
        Assert.Equal(afterOne.LocationId, afterTwo.LocationId);
    }

    [Fact]
    public async Task Capture_RefusesAThirdUploadAtOnePlaceUntilAnAdIsVerified()
    {
        var client = await ArrangeSignedInClientAsync();

        await CaptureSucceedsAsync(client, media: TestMedia.Jpeg());

        await CaptureSucceedsAsync(
            client,
            capturedAt: CapturedAt.AddMinutes(5),
            media: TestMedia.Jpeg());

        var response = await CaptureAsync(
            client,
            capturedAt: CapturedAt.AddMinutes(10),
            media: TestMedia.Jpeg());

        // 403 with its own code, because the client has to do something specific about it: open an
        // ad. There is no ad provider yet (I-12), so today nothing can lift this.
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(ErrorCodes.RewardedAdRequired, (await ErrorAsync(response)).Error.Code);

        // And nothing was stored by the attempt.
        Assert.Equal(2, (await AllowanceAsync(client)).StoredMediaCount);
    }

    [Fact]
    public async Task Capture_OfTextAloneIsNeverChargedAgainstTheAllowance()
    {
        var client = await ArrangeSignedInClientAsync();

        await CaptureSucceedsAsync(client, text: "One.");

        await CaptureSucceedsAsync(
            client,
            capturedAt: CapturedAt.AddMinutes(5),
            text: "Two.");

        await CaptureSucceedsAsync(
            client,
            capturedAt: CapturedAt.AddMinutes(10),
            text: "Three.");

        // The allowance counts files, not Moments: the limits are about storage (D-49).
        var allowance = await AllowanceAsync(client);

        Assert.Equal(MomentLimits.FreeMediaUploadsPerLocation, allowance.FreeUploadsRemaining);
        Assert.Equal(0, allowance.StoredMediaCount);
    }

    [Fact]
    public async Task Allowance_IsPerPlaceRatherThanPerAccount()
    {
        var client = await ArrangeSignedInClientAsync();

        await CaptureSucceedsAsync(client, media: TestMedia.Jpeg());

        await CaptureSucceedsAsync(
            client,
            capturedAt: CapturedAt.AddMinutes(5),
            media: TestMedia.Jpeg());

        Assert.Equal(0, (await AllowanceAsync(client)).FreeUploadsRemaining);

        // A kilometre away is a different place, with its own untouched allowance.
        var elsewhere = await AllowanceAsync(client, FarLatitude);

        Assert.Null(elsewhere.LocationId);
        Assert.Equal(MomentLimits.FreeMediaUploadsPerLocation, elsewhere.FreeUploadsRemaining);
    }

    [Fact]
    public async Task Allowance_RefusesCoordinatesThatAreNotCoordinates()
    {
        var client = await ArrangeSignedInClientAsync();

        var response = await client.GetAsync(
            "/api/v1/moments/allowance?latitude=120&longitude=0");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.ValidationFailed, (await ErrorAsync(response)).Error.Code);
    }

    // ------------------------------------------------------------------ media

    [Fact]
    public async Task Media_IsServedThroughTheApiAndNotFromAPath()
    {
        var client = await ArrangeSignedInClientAsync();
        var bytes = TestMedia.Jpeg(777);

        var moment = await CaptureSucceedsAsync(client, media: bytes);

        var response = await client.GetAsync($"/api/v1/moments/{moment.ClientMomentId}/media");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);

        // Private photographs: no intermediary keeps a copy.
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? string.Empty);

        var served = await response.Content.ReadAsByteArrayAsync();

        Assert.Equal(bytes, served);
    }

    [Fact]
    public async Task Media_IsServedWithoutTheMetadataItArrivedWith()
    {
        var client = await ArrangeSignedInClientAsync();
        var withExif = TestMedia.JpegWithExif();

        var moment = await CaptureSucceedsAsync(client, media: withExif);

        var response = await client.GetAsync($"/api/v1/moments/{moment.ClientMomentId}/media");
        var served = await response.Content.ReadAsByteArrayAsync();

        // M-06, end to end and through the real endpoint: a photograph goes in with a coordinate
        // in its EXIF and comes back out without one. This is the only test in the suite that
        // covers the whole path - upload, strip, store, serve - and it is the one that would fail
        // if any later feature started serving the bytes from somewhere else.
        Assert.True(
            served.AsSpan().IndexOf(TestMedia.PrivateMarker) < 0,
            "The photograph's private metadata was served back to the client.");

        Assert.True(served.Length < withExif.Length);

        // And it is a JPEG still, not a truncated one.
        Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(0xFF, served[0]);
        Assert.Equal(0xD8, served[1]);
        Assert.Equal(0xD9, served[^1]);
    }

    [Fact]
    public async Task Capture_ReportsTheOrientationStrippingTookOutOfTheFile()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, media: TestMedia.JpegWithExif(6));

        // The orientation has to travel in the contract, because it no longer travels in the file.
        // A client that reads the file to decide how to rotate now sees every photograph the way
        // the sensor recorded it - which for a phone held upright is sideways.
        Assert.Equal(MediaOrientationDto.Rotate90, moment.Media!.Orientation);
    }

    [Fact]
    public async Task Capture_ReportsNoRotationForAPhotographThatCarriedNoMetadata()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, media: TestMedia.Jpeg());

        Assert.Equal(MediaOrientationDto.Normal, moment.Media!.Orientation);
    }

    [Fact]
    public async Task Capture_ReportsTheSizeOfTheStrippedFileRatherThanTheUpload()
    {
        var client = await ArrangeSignedInClientAsync();
        var withExif = TestMedia.JpegWithExif();

        var moment = await CaptureSucceedsAsync(client, media: withExif);

        var response = await client.GetAsync($"/api/v1/moments/{moment.ClientMomentId}/media");
        var served = await response.Content.ReadAsByteArrayAsync();

        // The number a client uses to show a download's progress has to be the number of bytes it
        // is going to get, not the number it sent.
        Assert.Equal(served.Length, moment.Media!.ByteSize);
        Assert.True(moment.Media.ByteSize < withExif.Length);
    }

    [Fact]
    public async Task Capture_RefusesAPhotographWhoseStructureCannotBeRead()
    {
        var client = await ArrangeSignedInClientAsync();

        // A JPEG signature with nothing parseable behind it. It would have been accepted before
        // stripping existed, because a signature check reads three bytes. It is refused now, and
        // that is the strict reading of M-06 rather than an accident.
        var response = await CaptureAsync(client, media: [0xFF, 0xD8, 0xFF, 0x11, 0x22, 0x33]);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Media_OfAMomentThatHasNoFileIsNotFound()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, text: "Words only.");

        var response = await client.GetAsync($"/api/v1/moments/{moment.ClientMomentId}/media");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Media_CanBeSwappedAndTheSwapIsChargedLikeAnyUpload()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, media: TestMedia.Jpeg(500));

        using var form = new MultipartFormDataContent
        {
            { new StringContent(Latitude.ToString(CultureInfo.InvariantCulture)), "latitude" },
            { new StringContent(Longitude.ToString(CultureInfo.InvariantCulture)), "longitude" },
            { new StringContent("8"), "accuracyMeters" },
        };

        var replacement = new ByteArrayContent(TestMedia.Jpeg(900));

        replacement.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(replacement, "media", "photo.jpg");

        var response = await client.PutAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/media",
            form);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var updated = await response.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        Assert.Equal(900, updated!.Media!.ByteSize);

        var allowance = await AllowanceAsync(client);

        // One file stored, two free uploads spent: a swap is an upload (I-33), and the slot it
        // freed did not refund anything.
        Assert.Equal(1, allowance.StoredMediaCount);
        Assert.Equal(0, allowance.FreeUploadsRemaining);
    }

    [Fact]
    public async Task Media_RemovalFreesTheSlotWithoutRefundingTheFreeUpload()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, media: TestMedia.Jpeg());

        var response = await client.DeleteAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/media");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var updated = await response.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        Assert.Null(updated!.Media);

        var allowance = await AllowanceAsync(client);

        Assert.Equal(0, allowance.StoredMediaCount);

        // The sequence the user described in words: the free tier never refills (D-49).
        Assert.Equal(1, allowance.FreeUploadsRemaining);
    }

    // ------------------------------------------------------- editing in place

    [Fact]
    public async Task EditText_IsAllowedWhileTheUserIsStillAtThePlace()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, text: "First words.");

        var response = await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/text",
            new EditMomentTextRequest { Text = "Better words.", CurrentFix = Fix() },
            JsonOptions);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var updated = await response.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        Assert.Equal("Better words.", updated!.Text);
    }

    [Fact]
    public async Task EditText_IsRefusedOnceTheUserHasWalkedAway()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, text: "First words.");

        var response = await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/text",
            new EditMomentTextRequest
            {
                Text = "Written from somewhere else.",
                CurrentFix = Fix(latitude: FarLatitude),
            },
            JsonOptions);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(ErrorCodes.OutsideMomentRadius, (await ErrorAsync(response)).Error.Code);
    }

    [Fact]
    public async Task EditText_IsRefusedWhenTheFixIsTooVagueToPlaceAnybody()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, text: "First words.");

        var response = await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/text",
            new EditMomentTextRequest
            {
                Text = "Written from roughly here.",
                CurrentFix = Fix(accuracy: 500),
            },
            JsonOptions);

        // A fix vaguer than the radius establishes nothing, so the rule cannot be applied and the
        // edit is refused rather than permitted by default (D-59).
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.CurrentLocationUnknown, (await ErrorAsync(response)).Error.Code);
    }

    [Fact]
    public async Task EditText_RequiresAFixAtAll()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, text: "First words.");

        var response = await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/text",
            new EditMomentTextRequest { Text = "No fix sent." },
            JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task RemoveText_IsAllowedFromAnywhere()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(
            client,
            text: "Words and a picture.",
            media: TestMedia.Jpeg());

        // No fix at all, from anywhere: taking something down is closer to deletion than to
        // editing, and deletion is always allowed.
        var response = await client.DeleteAsync($"/api/v1/moments/{moment.ClientMomentId}/text");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var updated = await response.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        Assert.Null(updated!.Text);
        Assert.Equal(0, updated.TextGraphemeLength);
        Assert.NotNull(updated.Media);
    }

    [Fact]
    public async Task RemoveText_IsRefusedWhenItWouldEmptyTheMoment()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, text: "Only words.");

        var response = await client.DeleteAsync($"/api/v1/moments/{moment.ClientMomentId}/text");

        // A Moment with neither text nor a file is not a Moment. Delete it instead.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ChangeVisibility_IsNotFrozenByDistance()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, text: "Shared, then not.");

        var response = await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/visibility",
            new ChangeMomentVisibilityRequest { Visibility = MomentVisibilityDto.Public },
            JsonOptions);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var updated = await response.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        Assert.Equal(MomentVisibilityDto.Public, updated!.Visibility);

        // No fix is sent and none is needed. A product that let somebody make a Moment public from
        // anywhere but required a 100 m pilgrimage to take it back would be indefensible.
        var retracted = await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/visibility",
            new ChangeMomentVisibilityRequest { Visibility = MomentVisibilityDto.OnlyMe },
            JsonOptions);

        Assert.Equal(HttpStatusCode.OK, retracted.StatusCode);
    }

    // --------------------------------------------------------------- deletion

    [Fact]
    public async Task Delete_RemovesTheMomentAndItsFileFromAnywhere()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, media: TestMedia.Jpeg());

        var deleted = await client.DeleteAsync($"/api/v1/moments/{moment.ClientMomentId}");

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var afterwards = await client.GetAsync($"/api/v1/moments/{moment.ClientMomentId}");

        Assert.Equal(HttpStatusCode.NotFound, afterwards.StatusCode);

        var media = await client.GetAsync($"/api/v1/moments/{moment.ClientMomentId}/media");

        Assert.Equal(HttpStatusCode.NotFound, media.StatusCode);

        var allowance = await AllowanceAsync(client);

        // The slot is free again; the free upload is still spent.
        Assert.Equal(0, allowance.StoredMediaCount);
        Assert.Equal(1, allowance.FreeUploadsRemaining);
    }

    [Fact]
    public async Task Delete_OfAMomentAlreadyGoneIsNotFoundRatherThanAFailureToRetry()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, text: "Brief.");

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await client.DeleteAsync($"/api/v1/moments/{moment.ClientMomentId}")).StatusCode);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.DeleteAsync($"/api/v1/moments/{moment.ClientMomentId}")).StatusCode);
    }

    // --------------------------------------------------------- reading others

    [Fact]
    public async Task AMomentBelongingToAnotherAccountIsIndistinguishableFromOneThatDoesNotExist()
    {
        var owner = await ArrangeSignedInClientAsync();
        var stranger = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(owner, media: TestMedia.Jpeg());

        // Not found rather than forbidden: a 403 would confirm that the identifier is in use.
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await stranger.GetAsync($"/api/v1/moments/{moment.ClientMomentId}")).StatusCode);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await stranger.GetAsync($"/api/v1/moments/{moment.ClientMomentId}/media")).StatusCode);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await stranger.DeleteAsync($"/api/v1/moments/{moment.ClientMomentId}")).StatusCode);

        // And the owner's Moment is untouched by all of that.
        Assert.Equal(
            HttpStatusCode.OK,
            (await owner.GetAsync($"/api/v1/moments/{moment.ClientMomentId}")).StatusCode);
    }

    [Fact]
    public async Task AnotherAccountsCaptureDoesNotTouchThisAccountsAllowance()
    {
        var first = await ArrangeSignedInClientAsync();
        var second = await ArrangeSignedInClientAsync();

        await CaptureSucceedsAsync(first, media: TestMedia.Jpeg());
        await CaptureSucceedsAsync(
            first,
            capturedAt: CapturedAt.AddMinutes(5),
            media: TestMedia.Jpeg());

        Assert.Equal(0, (await AllowanceAsync(first)).FreeUploadsRemaining);

        // The same coordinates, a different account: the allowance is per user and per place.
        var untouched = await AllowanceAsync(second);

        Assert.Null(untouched.LocationId);
        Assert.Equal(MomentLimits.FreeMediaUploadsPerLocation, untouched.FreeUploadsRemaining);
    }

    [Theory]
    [InlineData("GET", "/api/v1/moments")]
    [InlineData("GET", "/api/v1/moments/allowance?latitude=0&longitude=0")]
    [InlineData("POST", "/api/v1/moments")]
    [InlineData("GET", "/api/v1/moments/some-id")]
    [InlineData("GET", "/api/v1/moments/some-id/media")]
    [InlineData("DELETE", "/api/v1/moments/some-id")]
    public async Task EveryRouteRequiresAnAccessToken(string method, string route)
    {
        var client = factory.CreateClient();

        using var request = new HttpRequestMessage(new HttpMethod(method), route);

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---------------------------------------------------- the published shape

    [Fact]
    public async Task OpenApiDocument_DescribesCaptureAsAMultipartFormAndTheEnumsAsNames()
    {
        // The journey suite has the same test for the same reason: the document and the traffic
        // disagreed once. Here there is a second thing to get wrong - a capture is multipart, and
        // a document claiming application/json would send whoever writes the client down a road
        // that cannot work.
        var client = factory.CreateClient();

        var document = await client.GetFromJsonAsync<JsonDocument>("/openapi/v1.json");

        Assert.NotNull(document);

        var capture = document.RootElement
            .GetProperty("paths")
            .GetProperty("/api/v1/moments")
            .GetProperty("post")
            .GetProperty("requestBody")
            .GetProperty("content");

        Assert.True(capture.TryGetProperty("multipart/form-data", out _));
        Assert.False(capture.TryGetProperty("application/json", out _));

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        static string[] ValuesOf(JsonElement schemas, string name)
        {
            var values = schemas.GetProperty(name).GetProperty("enum");

            return [.. values.EnumerateArray()
                .Where(value => value.ValueKind == JsonValueKind.String)
                .Select(value => value.GetString()!)];
        }

        Assert.Equal(
            ["onlyMe", "earthMate", "public"],
            ValuesOf(schemas, nameof(MomentVisibilityDto)));

        Assert.Equal(["photo", "video"], ValuesOf(schemas, nameof(MomentMediaKindDto)));

        Assert.Equal(
            ["free", "requiresAd", "atCapacity"],
            ValuesOf(schemas, nameof(MediaUploadVerdictDto)));

        Assert.Equal(
            ["free", "rewardedAd"],
            ValuesOf(schemas, nameof(MediaUploadTierDto)));
    }

    // ------------------------------------------------------------------- list

    [Fact]
    public async Task List_NarrowsToAWindowOfCaptureTimes()
    {
        var client = await ArrangeSignedInClientAsync();

        // Both in the past: a capture claiming to be from the future is refused as clock skew,
        // which is a rule worth bumping into here rather than discovering in the field.
        await CaptureSucceedsAsync(client, text: "This morning.");
        await CaptureSucceedsAsync(
            client,
            capturedAt: CapturedAt.AddDays(-2),
            text: "Two days ago.");

        var window = await client.GetFromJsonAsync<MomentListResponse>(
            $"/api/v1/moments?from={Uri.EscapeDataString(CapturedAt.AddDays(-1).ToString("O"))}",
            JsonOptions);

        Assert.NotNull(window);
        Assert.Single(window.Moments);
        Assert.Equal("This morning.", window.Moments[0].Text);
    }

    [Fact]
    public async Task List_OfAWindowGivenTheWrongWayRoundIsEmptyRatherThanSwapped()
    {
        var client = await ArrangeSignedInClientAsync();

        await CaptureSucceedsAsync(client, text: "Somewhere in there.");

        var from = Uri.EscapeDataString(CapturedAt.ToString("O"));
        var to = Uri.EscapeDataString(CapturedAt.AddDays(-2).ToString("O"));

        var listed = await client.GetFromJsonAsync<MomentListResponse>(
            $"/api/v1/moments?from={from}&to={to}",
            JsonOptions);

        // Answering a different question than the one asked is worse than answering nothing.
        Assert.NotNull(listed);
        Assert.Empty(listed.Moments);
    }

    // ------------------------------------------- what Globe published (I-39)

    /// <summary>
    /// The owner is told what Globe shows of their place, and only once there is something to tell.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>These are the one place in this product where an approximated coordinate is served
    /// alongside the exact one.</strong> Everywhere else that would be the leak A-01 exists to
    /// prevent; here the recipient is the person both numbers describe, and the approximation is
    /// the answer to "what did you tell everybody else?".
    /// </para>
    /// <para>
    /// The assertion that carries the privacy claim is <see
    /// cref="ThePublicPointIsTheApproximationAndNotTheCapture"/>: the reported point must differ
    /// from the capture and must sit inside the radius it reports. A response that echoed the real
    /// coordinate here would look perfectly correct to every other test in this file.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task APrivateMomentHasNoPublishedPoint()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, text: "Kept to myself.");

        // Null rather than a point at the origin, or the capture repeated: a place that has never
        // published has nothing to report, and saying so is different from saying "here".
        Assert.Null(moment.PublicPoint);
    }

    [Fact]
    public async Task APublicCaptureReportsItsPublishedPointImmediately()
    {
        var client = await ArrangeSignedInClientAsync();

        using var form = CaptureForm(
            NewClientId(),
            CapturedAt,
            visibility: "public",
            text: "On the map.");

        var response = await client.PostAsync("/api/v1/moments", form);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var moment = await response.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        // In the capture response itself, not one request later. The place publishes inside the
        // same transaction, so an owner who had to re-fetch to learn what was published would be
        // learning it after the fact.
        Assert.NotNull(moment!.PublicPoint);
        Assert.Equal(
            PublicLocationProjector.MaxPublishedErrorMeters,
            moment.PublicPoint!.RadiusMeters);
    }

    [Fact]
    public async Task ThePublicPointIsTheApproximationAndNotTheCapture()
    {
        var client = await ArrangeSignedInClientAsync();

        using var form = CaptureForm(
            NewClientId(),
            CapturedAt,
            visibility: "public",
            text: "Somewhere near here.");

        var response = await client.PostAsync("/api/v1/moments", form);
        var moment = await response.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        var point = moment!.PublicPoint;

        Assert.NotNull(point);

        // Not the capture. An offset of zero is astronomically unlikely and would mean the
        // projector was bypassed.
        Assert.NotEqual(moment.Latitude, point!.Latitude);
        Assert.NotEqual(moment.Longitude, point.Longitude);

        // Three decimal places, like the column it came out of - so this is the stored published
        // value rather than something recomputed on the way out.
        Assert.Equal(Math.Round(point.Latitude, 3), point.Latitude);
        Assert.Equal(Math.Round(point.Longitude, 3), point.Longitude);

        // And inside the radius it reports, which is what makes the circle a drawable promise
        // rather than a decoration.
        var error = Geo.DistanceMeters(
            moment.Latitude,
            moment.Longitude,
            point.Latitude,
            point.Longitude);

        Assert.InRange(error, 0, point.RadiusMeters);
    }

    [Fact]
    public async Task EveryMomentAtOnePlaceReportsTheSamePublishedPoint()
    {
        var client = await ArrangeSignedInClientAsync();

        using var first = CaptureForm(
            NewClientId(),
            CapturedAt,
            visibility: "public",
            text: "First time here.");

        using var second = CaptureForm(
            NewClientId(),
            CapturedAt.AddHours(2),
            visibility: "public",
            text: "Back again.");

        var one = await (await client.PostAsync("/api/v1/moments", first))
            .Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        var two = await (await client.PostAsync("/api/v1/moments", second))
            .Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        // D-72, visible to the owner: the point belongs to the place, so repetition publishes
        // nothing new. This is the property that makes Globe's clustering safe, and the owner can
        // now check it rather than being asked to believe it.
        Assert.Equal(one!.PublicPoint!.Latitude, two!.PublicPoint!.Latitude);
        Assert.Equal(one.PublicPoint.Longitude, two.PublicPoint.Longitude);
        Assert.Equal(one.PublicPoint.PublishedAt, two.PublicPoint.PublishedAt);
    }

    [Fact]
    public async Task APlaceThatHasBeenMadePrivateAgainStillReportsItsPublishedPoint()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, text: "Shared, then not.");

        Assert.Null(moment.PublicPoint);

        var published = await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/visibility",
            new ChangeMomentVisibilityRequest { Visibility = MomentVisibilityDto.Public },
            JsonOptions);

        var shared = await published.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        Assert.NotNull(shared!.PublicPoint);

        var retracted = await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/visibility",
            new ChangeMomentVisibilityRequest { Visibility = MomentVisibilityDto.OnlyMe },
            JsonOptions);

        var withdrawn = await retracted.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        // **The case an owner would most want to know about.** A place never un-publishes (D-73):
        // the point stands whatever the Moment's visibility becomes afterwards, and reporting it
        // only while something is public would hide exactly that. Unchanged, too - a withdrawal
        // that moved the point would let an observer average two of them.
        Assert.NotNull(withdrawn!.PublicPoint);
        Assert.Equal(shared.PublicPoint!.Latitude, withdrawn.PublicPoint!.Latitude);
        Assert.Equal(shared.PublicPoint.PublishedAt, withdrawn.PublicPoint.PublishedAt);
    }

    [Fact]
    public async Task ThePublishedPointIsReportedByEveryWayOfReadingAMoment()
    {
        var client = await ArrangeSignedInClientAsync();

        using var form = CaptureForm(
            NewClientId(),
            CapturedAt,
            visibility: "public",
            text: "Everywhere the same.");

        var captured = await (await client.PostAsync("/api/v1/moments", form))
            .Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        var fetched = await client.GetFromJsonAsync<MomentResponse>(
            $"/api/v1/moments/{captured!.ClientMomentId}",
            JsonOptions);

        var listed = await client.GetFromJsonAsync<MomentListResponse>(
            "/api/v1/moments",
            JsonOptions);

        var fromList = listed!.Moments
            .Single(entry => entry.ClientMomentId == captured.ClientMomentId);

        // Three readers, one answer. The detail and list queries each had to be told to load the
        // place; a reader that forgot would report "never published" for a published place, which
        // is the most misleading answer available.
        Assert.Equal(captured.PublicPoint!.Latitude, fetched!.PublicPoint!.Latitude);
        Assert.Equal(captured.PublicPoint.Latitude, fromList.PublicPoint!.Latitude);
    }

    [Fact]
    public async Task AnotherPlaceGetsItsOwnPublishedPoint()
    {
        var client = await ArrangeSignedInClientAsync();

        using var here = CaptureForm(
            NewClientId(),
            CapturedAt,
            visibility: "public",
            text: "Here.");

        using var there = CaptureForm(
            NewClientId(),
            CapturedAt,
            latitude: FarLatitude,
            visibility: "public",
            text: "There.");

        var one = await (await client.PostAsync("/api/v1/moments", here))
            .Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        var two = await (await client.PostAsync("/api/v1/moments", there))
            .Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        // Two anchors, two independent offsets. If these matched, the offset would not be keyed on
        // the place at all.
        Assert.NotEqual(one!.PublicPoint!.Latitude, two!.PublicPoint!.Latitude);
    }

    [Fact]
    public async Task WhatTheOwnerIsToldIsExactlyWhatGlobeShows()
    {
        var client = await ArrangeSignedInClientAsync();

        // A caption nothing else in the suite can produce.
        var caption = $"Owner and Globe agree {Guid.CreateVersion7():N}";

        // **And a place of its own, somewhere nothing else in this suite captures.** The test
        // database persists between runs and every other test here captures at the same anchor, so
        // a box around a published point near it fills up with other runs' Moments - past a hundred
        // of them the Globe query truncates, and this test fails having found nothing wrong. The
        // same defect part 4 hit from the other side (D-75); the cure there was a tighter claim,
        // and here it is a point nobody else is standing on.
        var scatter = Random.Shared;
        var latitude = scatter.NextDouble() * 120 - 60;
        var longitude = scatter.NextDouble() * 360 - 180;

        using var form = CaptureForm(
            NewClientId(),
            CapturedAt,
            latitude: latitude,
            longitude: longitude,
            visibility: "public",
            text: caption);

        var moment = await (await client.PostAsync("/api/v1/moments", form))
            .Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        var point = moment!.PublicPoint;

        Assert.NotNull(point);

        // A box around the point the owner was told about. A tenth of a degree is wide enough to
        // survive the rounding and narrow enough to stay inside the span limit.
        var query = string.Create(
            CultureInfo.InvariantCulture,
            $"/api/v1/globe/moments?south={point!.Latitude - 0.05}&north={point.Latitude + 0.05}&west={point.Longitude - 0.05}&east={point.Longitude + 0.05}");

        var globe = await client.GetFromJsonAsync<GlobeMomentsResponse>(query, JsonOptions);

        // `Single` on the caption rather than on the response: another run could in principle have
        // published within a tenth of a degree of a point chosen at random, and that would be a
        // coincidence rather than a defect.
        var published = globe!.Moments.Single(entry => entry.Text == caption);

        // **The second guard on the privacy claim, and the one shaped differently from the
        // first.** `ThePublicPointIsTheApproximationAndNotTheCapture` asks whether the reported
        // point looks like an approximation; this asks whether it is *the* approximation - the same
        // pair of numbers a stranger is served. A response that quietly echoed the real coordinate
        // would satisfy neither, and a response that invented a different approximation would
        // satisfy only the first.
        Assert.Equal(point.Latitude, published.Latitude);
        Assert.Equal(point.Longitude, published.Longitude);

        // And the exact coordinate is not what Globe was given, which is the claim the whole
        // surface rests on - asserted here too because this test is the one that holds both
        // responses at once.
        Assert.NotEqual(moment.Latitude, published.Latitude);
    }

    // ---- Never-public places, end to end (D-84, option B) ----

    [Fact]
    public async Task AMarkedPlaceRefusesToPublishThroughTheVisibilityEndpoint()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, text: "Home.");

        Assert.False(moment.PlaceNeverPublic);

        var marked = await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/place/never-public",
            new SetPlaceNeverPublicRequest { NeverPublic = true },
            JsonOptions);

        Assert.Equal(HttpStatusCode.OK, marked.StatusCode);

        var afterMarking = await marked.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        Assert.True(afterMarking!.PlaceNeverPublic);

        var published = await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/visibility",
            new ChangeMomentVisibilityRequest { Visibility = MomentVisibilityDto.Public },
            JsonOptions);

        Assert.Equal(HttpStatusCode.Forbidden, published.StatusCode);

        var error = await published.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions);

        // Its own code, because the client's repair is specific: withdraw the mark, then publish.
        // A generic `forbidden` would leave the app saying "not allowed" beside a switch that
        // would allow it.
        Assert.Equal(ErrorCodes.PlaceNeverPublic, error!.Error.Code);

        // Nothing was published and nothing moved. The refusal happens before the Moment is
        // touched, so there is no row stored as public with no point behind it.
        var reread = await client.GetFromJsonAsync<MomentResponse>(
            $"/api/v1/moments/{moment.ClientMomentId}",
            JsonOptions);

        Assert.Equal(MomentVisibilityDto.OnlyMe, reread!.Visibility);
        Assert.Null(reread.PublicPoint);
        Assert.True(reread.PlaceNeverPublic);
    }

    [Fact]
    public async Task AMarkedPlaceRefusesToPublishThroughTheCaptureEndpoint()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, text: "Home, again.");

        await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/place/never-public",
            new SetPlaceNeverPublicRequest { NeverPublic = true },
            JsonOptions);

        var response = await CaptureAsync(
            client,
            capturedAt: CapturedAt.AddMinutes(20),
            media: TestMedia.Jpeg(4_000),
            visibility: "public");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var error = await response.Content.ReadFromJsonAsync<ApiErrorResponse>(JsonOptions);

        Assert.Equal(ErrorCodes.PlaceNeverPublic, error!.Error.Code);

        // **The allowance was not spent and no file was written.** This is the assertion that would
        // catch the check being moved below the media step: the free tier never falls (D-49), so an
        // upload charged to a capture that was then refused could never be given back.
        var allowance = await client.GetFromJsonAsync<MomentAllowanceResponse>(
            string.Create(
                CultureInfo.InvariantCulture,
                $"/api/v1/moments/allowance?latitude={Latitude}&longitude={Longitude}"),
            JsonOptions);

        Assert.Equal(MomentLimits.FreeMediaUploadsPerLocation, allowance!.FreeUploadsRemaining);
        Assert.Equal(0, allowance.StoredMediaCount);
    }

    [Fact]
    public async Task MarkingAPublishedPlaceTakesItOffGlobeAndKeepsItsPoint()
    {
        var client = await ArrangeSignedInClientAsync();

        var caption = $"Marked after publishing {Guid.CreateVersion7():N}";

        // **Deliberately nowhere near Dhaka, which every other fixture uses.** Globe answers with
        // the newest hundred Moments in the box (D-76), and this suite's database accumulates
        // published places at one coordinate across runs - so a box around Dhaka can be full of
        // other tests' Moments, and "is mine on the map?" becomes a question about capture order
        // rather than about the flag. An empty corner of the world makes the assertion mean what it
        // says. This cost one failed run to learn, and the reason is written here rather than
        // rediscovered.
        using var form = CaptureForm(
            NewClientId(),
            CapturedAt,
            latitude: RemoteLatitude,
            longitude: RemoteLongitude,
            visibility: "public",
            text: caption);

        var moment = await (await client.PostAsync("/api/v1/moments", form))
            .Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        var point = moment!.PublicPoint;

        Assert.NotNull(point);

        var query = string.Create(
            CultureInfo.InvariantCulture,
            $"/api/v1/globe/moments?south={point!.Latitude - 0.05}&north={point.Latitude + 0.05}&west={point.Longitude - 0.05}&east={point.Longitude + 0.05}");

        var before = await client.GetFromJsonAsync<GlobeMomentsResponse>(query, JsonOptions);

        Assert.Contains(before!.Moments, entry => entry.Text == caption);

        var marked = await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/place/never-public",
            new SetPlaceNeverPublicRequest { NeverPublic = true },
            JsonOptions);

        var afterMarking = await marked.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        // **The Moment came back private, which is the operation working rather than a conflict.**
        // The caller sent a flag about a place and got a Moment whose visibility it did not
        // change; returning the row as it stood before the cascade would leave the screen
        // disagreeing with the server until the next refresh.
        Assert.Equal(MomentVisibilityDto.OnlyMe, afterMarking!.Visibility);
        Assert.True(afterMarking.PlaceNeverPublic);

        // **Gone from the public map.** Globe draws a place only where something public stands at
        // it, so emptying the place of public Moments is what empties the marker.
        var after = await client.GetFromJsonAsync<GlobeMomentsResponse>(query, JsonOptions);

        Assert.DoesNotContain(after!.Moments, entry => entry.Text == caption);

        // **And the point is still there, reported to its owner, unmoved.** It cannot be withdrawn
        // (D-73) and the product does not pretend otherwise: clearing it would let a later publish
        // take a second sample of the same truth, which is the averaging this whole scheme exists
        // to prevent.
        Assert.NotNull(afterMarking.PublicPoint);
        Assert.Equal(point.Latitude, afterMarking.PublicPoint!.Latitude);
        Assert.Equal(point.Longitude, afterMarking.PublicPoint.Longitude);
        Assert.Equal(point.PublishedAt, afterMarking.PublicPoint.PublishedAt);
    }

    [Fact]
    public async Task AFirstCaptureCanMarkThePlaceItCreates()
    {
        var client = await ArrangeSignedInClientAsync();

        using var form = CaptureForm(
            NewClientId(),
            CapturedAt,
            text: "First time here, and never on Globe.",
            placeNeverPublic: true);

        var response = await client.PostAsync("/api/v1/moments", form);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var moment = await response.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        // **The case the control exists for.** Standing at a place for the first time, there is no
        // Moment to address the dedicated route with - so without the form field the control could
        // only ever appear for places the device already knew about.
        Assert.True(moment!.PlaceNeverPublic);
        Assert.Null(moment.PublicPoint);
    }

    [Fact]
    public async Task ACaptureCannotBePublicAndMarkItsPlaceAtOnce()
    {
        var client = await ArrangeSignedInClientAsync();

        using var form = CaptureForm(
            NewClientId(),
            CapturedAt,
            visibility: "public",
            text: "Both at once.",
            placeNeverPublic: true);

        var response = await client.PostAsync("/api/v1/moments", form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        // Neither field applied, and nothing stored. Picking one for the user would mean either
        // publishing a place they asked to keep off Globe or silently storing a Moment they marked
        // public as private.
        var listed = await client.GetFromJsonAsync<MomentListResponse>(
            "/api/v1/moments",
            JsonOptions);

        Assert.Empty(listed!.Moments);
    }

    [Fact]
    public async Task WithdrawingTheMarkLetsThePlacePublishAgainOnItsOriginalPoint()
    {
        var client = await ArrangeSignedInClientAsync();

        using var form = CaptureForm(
            NewClientId(),
            CapturedAt,
            visibility: "public",
            text: "Published, withdrawn, published.");

        var moment = await (await client.PostAsync("/api/v1/moments", form))
            .Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        var point = moment!.PublicPoint;

        Assert.NotNull(point);

        await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/place/never-public",
            new SetPlaceNeverPublicRequest { NeverPublic = true },
            JsonOptions);

        var withdrawn = await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/place/never-public",
            new SetPlaceNeverPublicRequest { NeverPublic = false },
            JsonOptions);

        var afterWithdrawal = await withdrawn.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        Assert.False(afterWithdrawal!.PlaceNeverPublic);

        // Withdrawing restores the ability to publish; it does not publish, and it does not put
        // back the visibility the marking took away.
        Assert.Equal(MomentVisibilityDto.OnlyMe, afterWithdrawal.Visibility);

        var republished = await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/visibility",
            new ChangeMomentVisibilityRequest { Visibility = MomentVisibilityDto.Public },
            JsonOptions);

        Assert.Equal(HttpStatusCode.OK, republished.StatusCode);

        var again = await republished.Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        // **The same point, through the column rather than a recomputation.** If a round trip
        // through the flag moved the published point, a user flicking the control would hand an
        // observer a fresh sample of the same truth each time.
        Assert.Equal(point!.Latitude, again!.PublicPoint!.Latitude);
        Assert.Equal(point.Longitude, again.PublicPoint.Longitude);
        Assert.Equal(point.PublishedAt, again.PublicPoint.PublishedAt);
    }

    [Fact]
    public async Task MarkingWithoutSayingWhichWayIsRefused()
    {
        var client = await ArrangeSignedInClientAsync();

        var moment = await CaptureSucceedsAsync(client, text: "Which way?");

        var response = await client.PutAsJsonAsync(
            $"/api/v1/moments/{moment.ClientMomentId}/place/never-public",
            new { },
            JsonOptions);

        // The two directions of a privacy switch must not share a default, so an omitted field is
        // refused rather than read as "withdraw".
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task MarkingAPlaceAffectsNobodyElsesPlaceAtTheSameCoordinate()
    {
        var mine = await ArrangeSignedInClientAsync();
        var theirs = await ArrangeSignedInClientAsync();

        var myMoment = await CaptureSucceedsAsync(mine, text: "My corner.");

        var caption = $"Their corner {Guid.CreateVersion7():N}";

        using var form = CaptureForm(
            NewClientId(),
            CapturedAt,
            visibility: "public",
            text: caption);

        var theirMoment = await (await theirs.PostAsync("/api/v1/moments", form))
            .Content.ReadFromJsonAsync<MomentResponse>(JsonOptions);

        await mine.PutAsJsonAsync(
            $"/api/v1/moments/{myMoment.ClientMomentId}/place/never-public",
            new SetPlaceNeverPublicRequest { NeverPublic = true },
            JsonOptions);

        // **An anchor belongs to one user** (D-72), so two people capturing at one café hold two
        // rows - and one of them marking their row must not silence the other's Moment. This is
        // the test that would fail if the flag were ever keyed on a coordinate or a cell rather
        // than on the place row.
        var theirReread = await theirs.GetFromJsonAsync<MomentResponse>(
            $"/api/v1/moments/{theirMoment!.ClientMomentId}",
            JsonOptions);

        Assert.Equal(MomentVisibilityDto.Public, theirReread!.Visibility);
        Assert.False(theirReread.PlaceNeverPublic);
        Assert.NotNull(theirReread.PublicPoint);
    }
}
