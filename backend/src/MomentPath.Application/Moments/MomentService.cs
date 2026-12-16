using Microsoft.Extensions.Logging;
using MomentPath.Application.Privacy;
using MomentPath.Domain.Common;
using MomentPath.Domain.Moments;
using MomentPath.Domain.Tracking;

namespace MomentPath.Application.Moments;

/// <summary>
/// Capturing, editing and deleting Moments, and the allowance that gates their media.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Every limit is enforced here, on the server, and none of them can be passed in.</strong>
/// The allowance comes from the location anchor, the ad entitlement comes from
/// <see cref="IRewardedAdEntitlement"/>, the byte count and the video duration come from the media
/// store's own measurements, and the text length comes from <see cref="MomentText"/>. There is no
/// parameter on any method here that a client could fill in to change what something costs.
/// </para>
/// <para>
/// <strong>Two orderings in here are load-bearing, and both are chosen against the user's
/// disadvantage.</strong> Bytes are written before a rewarded ad is consumed, so a video refused
/// for being too long never costs somebody the ad they watched. And stored bytes are deleted only
/// after the row that stopped pointing at them has been committed, so a failed commit leaves a
/// file nobody points at rather than a Moment pointing at nothing.
/// </para>
/// <para>
/// Capture is idempotent on the device's own identifier, because a capture is made offline and the
/// upload queue cannot tell a lost request from a lost response (M-08). A retry resolves to the
/// Moment the first attempt created and the retried bytes are discarded, which is what stops a
/// flaky network from spending somebody's allowance twice.
/// </para>
/// </remarks>
public sealed class MomentService(
    IMomentStore store,
    IMediaStore mediaStore,
    IRewardedAdEntitlement adEntitlement,
    PublicLocationPublisher publicLocations,
    TimeProvider timeProvider,
    ILogger<MomentService> logger)
{
    public const int MaxMomentListLimit = 100;

    public const int DefaultMomentListLimit = 30;

    /// <summary>
    /// What the next upload at a place would cost, before the user captures anything.
    /// </summary>
    /// <remarks>
    /// Both verdicts are returned, because the answers differ: a user holding five photos at a
    /// place cannot add a sixth at any price, but may always swap one. A screen that offered only
    /// the first number would tell them their place was full when it was not.
    /// </remarks>
    public async Task<MomentResult<MomentAllowance>> GetAllowanceAsync(
        Guid userId,
        double latitude,
        double longitude,
        CancellationToken cancellationToken)
    {
        if (!Geo.IsValidLatitude(latitude) || !Geo.IsValidLongitude(longitude))
        {
            return MomentResult<MomentAllowance>.Failure(
                MomentFailureReason.InvalidRequest,
                "A latitude within ±90 and a longitude within ±180 are required.");
        }

        var location = await FindAnchorNearAsync(userId, latitude, longitude, cancellationToken);

        return MomentResult<MomentAllowance>.Success(
            location is null ? MomentAllowance.Untouched : Describe(location));
    }

    /// <summary>
    /// Stores a capture: text, one photo or video, or both.
    /// </summary>
    public async Task<MomentResult<CapturedMoment>> CaptureAsync(
        Guid userId,
        CaptureMomentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string clientMomentId;
        MomentText? text;

        try
        {
            clientMomentId = ClientIdentifier.Normalise(request.ClientMomentId, "moment");
            text = ParseText(request.Text);
        }
        catch (DomainException exception)
        {
            return Invalid<CapturedMoment>(exception);
        }

        MomentMediaKind? kind = null;

        if (request.Media is { } upload)
        {
            if (!MomentMediaFormat.TryResolve(upload.ContentType, out var resolved, out _))
            {
                return MomentResult<CapturedMoment>.Failure(
                    MomentFailureReason.UnsupportedMediaType,
                    "Only photos and videos taken with this app can be uploaded.");
            }

            kind = resolved;
        }

        if (text is null && kind is null)
        {
            return MomentResult<CapturedMoment>.Failure(
                MomentFailureReason.InvalidRequest,
                "A Moment must carry text, a photo or a video.");
        }

        if (!Geo.IsValidLatitude(request.Latitude) || !Geo.IsValidLongitude(request.Longitude))
        {
            return MomentResult<CapturedMoment>.Failure(
                MomentFailureReason.InvalidRequest,
                "A latitude within ±90 and a longitude within ±180 are required.");
        }

        // The two fields contradict each other, so neither is applied (D-84, option B). Resolving
        // it either way would be the server deciding something the user did not: honouring the
        // visibility publishes a place they asked to keep off Globe, and honouring the flag
        // silently stores a Moment they marked public as private.
        if (request.PlaceNeverPublic && request.Visibility == MomentVisibility.Public)
        {
            return MomentResult<CapturedMoment>.Failure(
                MomentFailureReason.InvalidRequest,
                "A Moment cannot be public at a place marked never public.");
        }

        // Before anything else, and before a single byte is written: a retry of a capture that
        // already landed must resolve to the Moment it created rather than spending the allowance
        // again. The bytes it re-sent are discarded.
        var existing = await store.FindMomentAsync(userId, clientMomentId, cancellationToken);

        if (existing is not null)
        {
            logger.LogInformation(
                "Capture {ClientMomentId} for user {UserId} was already stored; treating this " +
                "upload as a retry.",
                clientMomentId,
                userId);

            return MomentResult<CapturedMoment>.Success(new CapturedMoment(existing, false));
        }

        var now = timeProvider.GetUtcNow();

        var location = await FindAnchorNearAsync(
            userId,
            request.Latitude,
            request.Longitude,
            cancellationToken);

        var locationIsNew = location is null;

        if (location is null)
        {
            try
            {
                location = MomentLocation.Create(
                    userId,
                    request.Latitude,
                    request.Longitude,
                    now);
            }
            catch (DomainException exception)
            {
                return Invalid<CapturedMoment>(exception);
            }
        }
        else if (location.IsNeverPublic && request.Visibility == MomentVisibility.Public)
        {
            // **Before a byte is written and before the allowance is touched** (D-84, option B).
            // The check has to sit here rather than beside the publish below, because by then the
            // media has been stored and charged - and a capture refused after that has either
            // spent a free upload on nothing or left the service undoing work it should not have
            // started. A new place cannot reach this: a place created by this very request has no
            // flag yet, and the request's own flag is handled after the Moment is built.
            return MomentResult<CapturedMoment>.Failure(
                MomentFailureReason.PlaceIsNeverPublic,
                "This place is marked never public. Change that first to put a Moment here on "
                    + "Globe.");
        }
        else if (await store.HasMomentAtAsync(
                     userId,
                     location.Id,
                     request.CapturedAt,
                     cancellationToken))
        {
            // D-49: two captures the device timed to the same instant in the same place are one
            // capture sent twice under two identifiers. A retry never reaches this, because it is
            // resolved by its own identifier above.
            return MomentResult<CapturedMoment>.Failure(
                MomentFailureReason.DuplicateCapture,
                "There is already a Moment here from that exact moment.");
        }

        MomentMediaDraft? draft = null;

        if (kind is { } mediaKind)
        {
            var charge = await ChargeAndStoreAsync(
                userId,
                location,
                mediaKind,
                request.Media!.Content,
                isReplacement: false,
                now,
                cancellationToken);

            if (charge.Failure is { } failure)
            {
                return MomentResult<CapturedMoment>.Failure(failure.Reason, failure.Message);
            }

            draft = charge.Draft;
        }

        Moment moment;

        try
        {
            moment = Moment.Create(
                userId,
                location.Id,
                clientMomentId,
                request.CapturedAt,
                request.Latitude,
                request.Longitude,
                request.AccuracyMeters,
                request.IsMocked,
                request.Visibility,
                text,
                draft,
                now);
        }
        catch (DomainException exception)
        {
            await DiscardAsync(draft?.StorageKey, cancellationToken);

            return Invalid<CapturedMoment>(exception);
        }

        // A place acquires its approximated point the moment something at it becomes public, and
        // not before (A-02, D-72). Done here rather than in Moment.Create because the place is a
        // different aggregate and the key is not the domain's to hold.
        if (request.Visibility == MomentVisibility.Public)
        {
            publicLocations.Publish(location, now);
        }

        // **After the publish branch, and the two cannot both run** - the contradiction was
        // refused above, so a request that reaches here asking for the flag is not also asking to
        // publish. It goes through the same helper the endpoint uses, which is what keeps "mark a
        // place" meaning one thing: at a place that already exists and already has public Moments,
        // a capture that raises the flag empties the marker exactly as the viewer's control would.
        if (request.PlaceNeverPublic)
        {
            await MarkPlaceNeverPublicAsync(userId, location, now, cancellationToken);
        }

        if (locationIsNew)
        {
            store.AddLocation(location);
        }

        store.AddMoment(moment);

        try
        {
            await store.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateMomentException exception)
        {
            await DiscardAsync(draft?.StorageKey, cancellationToken);

            logger.LogWarning(
                exception,
                "Concurrent write detected while storing capture {ClientMomentId}.",
                clientMomentId);

            return MomentResult<CapturedMoment>.Failure(MomentFailureReason.ConcurrentWrite);
        }

        // No coordinates and no capture time: a Moment being stored is worth logging, and where
        // somebody was is not.
        logger.LogInformation(
            "Stored Moment {ClientMomentId} for user {UserId}; carries media: {HasMedia}, tier " +
            "{Tier}.",
            clientMomentId,
            userId,
            draft is not null,
            draft?.UploadTier);

        return MomentResult<CapturedMoment>.Success(new CapturedMoment(moment, true));
    }

    public async Task<MomentResult<Moment>> GetAsync(
        Guid userId,
        string clientMomentId,
        CancellationToken cancellationToken)
    {
        var moment = await store.FindMomentAsync(userId, clientMomentId, cancellationToken);

        return moment is null
            ? MomentResult<Moment>.Failure(MomentFailureReason.MomentNotFound)
            : MomentResult<Moment>.Success(moment);
    }

    /// <summary>The owner's Moments, newest capture first, optionally narrowed to a window.</summary>
    /// <remarks>
    /// A window whose bounds are the wrong way round returns nothing rather than being quietly
    /// swapped, which is the rule the journey history follows: reversing it would answer a question
    /// nobody asked, and an empty list is at least visibly wrong.
    /// </remarks>
    public async Task<IReadOnlyList<Moment>> ListAsync(
        Guid userId,
        MomentListFilter? filter,
        int? limit,
        CancellationToken cancellationToken)
    {
        var effectiveLimit = Math.Clamp(limit ?? DefaultMomentListLimit, 1, MaxMomentListLimit);
        var effectiveFilter = filter ?? MomentListFilter.Unfiltered;

        if (effectiveFilter is { From: { } from, To: { } to } && from > to)
        {
            return [];
        }

        return await store.ListMomentsAsync(
            userId,
            effectiveFilter,
            effectiveLimit,
            cancellationToken);
    }

    /// <summary>Rewrites a Moment's text, which needs the user to still be there (D-52).</summary>
    public async Task<MomentResult<Moment>> EditTextAsync(
        Guid userId,
        string clientMomentId,
        string? text,
        DeviceFix? currentFix,
        CancellationToken cancellationToken)
    {
        var moment = await store.FindMomentAsync(userId, clientMomentId, cancellationToken);

        if (moment is null)
        {
            return MomentResult<Moment>.Failure(MomentFailureReason.MomentNotFound);
        }

        MomentText parsed;

        try
        {
            parsed = MomentText.Create(text);
        }
        catch (DomainException exception)
        {
            return Invalid<Moment>(exception);
        }

        if (CheckFix(moment, currentFix) is { } refusal)
        {
            return MomentResult<Moment>.Failure(refusal.Reason, refusal.Message);
        }

        var now = timeProvider.GetUtcNow();

        try
        {
            moment.EditText(
                parsed,
                currentFix!.Latitude,
                currentFix.Longitude,
                currentFix.AccuracyMeters,
                now);
        }
        catch (DomainException exception)
        {
            return Invalid<Moment>(exception);
        }

        await store.SaveChangesAsync(cancellationToken);

        return MomentResult<Moment>.Success(moment);
    }

    /// <summary>
    /// Deletes a Moment's text, which stays available wherever the user is (D-52).
    /// </summary>
    public async Task<MomentResult<Moment>> RemoveTextAsync(
        Guid userId,
        string clientMomentId,
        CancellationToken cancellationToken)
    {
        var moment = await store.FindMomentAsync(userId, clientMomentId, cancellationToken);

        if (moment is null)
        {
            return MomentResult<Moment>.Failure(MomentFailureReason.MomentNotFound);
        }

        try
        {
            moment.RemoveText(timeProvider.GetUtcNow());
        }
        catch (DomainException exception)
        {
            return Invalid<Moment>(exception);
        }

        await store.SaveChangesAsync(cancellationToken);

        return MomentResult<Moment>.Success(moment);
    }

    /// <summary>
    /// Adds or swaps a Moment's photo or video, which needs the user to still be there (D-52).
    /// </summary>
    /// <remarks>
    /// Charged against the location's allowance like any other upload (D-49), so it is free while
    /// the free tier lasts and behind an ad afterwards - the reading recorded as I-33. The bytes
    /// the swap displaced are deleted only after the row has been committed.
    /// </remarks>
    public async Task<MomentResult<Moment>> SetMediaAsync(
        Guid userId,
        string clientMomentId,
        MediaUpload upload,
        DeviceFix? currentFix,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upload);

        var moment = await store.FindMomentAsync(userId, clientMomentId, cancellationToken);

        if (moment is null)
        {
            return MomentResult<Moment>.Failure(MomentFailureReason.MomentNotFound);
        }

        // Checked before a byte is written, because an edit from the wrong place is refused
        // whatever it carries and there is no reason to spend a user's upload bandwidth finding
        // that out.
        if (CheckFix(moment, currentFix) is { } refusal)
        {
            return MomentResult<Moment>.Failure(refusal.Reason, refusal.Message);
        }

        if (!MomentMediaFormat.TryResolve(upload.ContentType, out var kind, out _))
        {
            return MomentResult<Moment>.Failure(
                MomentFailureReason.UnsupportedMediaType,
                "Only photos and videos taken with this app can be uploaded.");
        }

        var location = await store.FindLocationAsync(userId, moment.LocationId, cancellationToken);

        if (location is null)
        {
            // The anchor is what holds the allowance; without it there is no rule to apply, and
            // guessing one would be inventing an entitlement.
            logger.LogError(
                "Moment {ClientMomentId} refers to location {LocationId}, which was not found.",
                clientMomentId,
                moment.LocationId);

            return MomentResult<Moment>.Failure(MomentFailureReason.MomentNotFound);
        }

        var now = timeProvider.GetUtcNow();

        var charge = await ChargeAndStoreAsync(
            userId,
            location,
            kind,
            upload.Content,
            isReplacement: moment.HasMedia,
            now,
            cancellationToken);

        if (charge.Failure is { } chargeFailure)
        {
            return MomentResult<Moment>.Failure(chargeFailure.Reason, chargeFailure.Message);
        }

        string? displaced;

        try
        {
            displaced = moment.SetMedia(
                charge.Draft!,
                currentFix!.Latitude,
                currentFix.Longitude,
                currentFix.AccuracyMeters,
                now);
        }
        catch (DomainException exception)
        {
            await DiscardAsync(charge.Draft!.StorageKey, cancellationToken);

            return Invalid<Moment>(exception);
        }

        await store.SaveChangesAsync(cancellationToken);

        // Only now. Until this line the row still pointed at these bytes, and deleting them first
        // would have turned a failed commit into a Moment showing a photo that no longer exists.
        await DiscardAsync(displaced, cancellationToken);

        return MomentResult<Moment>.Success(moment);
    }

    /// <summary>
    /// Deletes a Moment's photo or video, wherever the user is (D-52), freeing a stored slot.
    /// </summary>
    /// <remarks>
    /// The freed slot does not refund a free upload (D-49), so the next upload here still costs an
    /// ad once the free tier has been spent. That is the sequence the user described in words.
    /// </remarks>
    public async Task<MomentResult<Moment>> RemoveMediaAsync(
        Guid userId,
        string clientMomentId,
        CancellationToken cancellationToken)
    {
        var moment = await store.FindMomentAsync(userId, clientMomentId, cancellationToken);

        if (moment is null)
        {
            return MomentResult<Moment>.Failure(MomentFailureReason.MomentNotFound);
        }

        var location = await store.FindLocationAsync(userId, moment.LocationId, cancellationToken);
        var now = timeProvider.GetUtcNow();

        string removed;

        try
        {
            removed = moment.RemoveMedia(now);
            location?.RegisterMediaRemoved(now);
        }
        catch (DomainException exception)
        {
            return Invalid<Moment>(exception);
        }

        await store.SaveChangesAsync(cancellationToken);
        await DiscardAsync(removed, cancellationToken);

        return MomentResult<Moment>.Success(moment);
    }

    /// <summary>Changes who may see a Moment. Not frozen by D-52 - see D-59 and I-34.</summary>
    public async Task<MomentResult<Moment>> ChangeVisibilityAsync(
        Guid userId,
        string clientMomentId,
        MomentVisibility visibility,
        CancellationToken cancellationToken)
    {
        var moment = await store.FindMomentAsync(userId, clientMomentId, cancellationToken);

        if (moment is null)
        {
            return MomentResult<Moment>.Failure(MomentFailureReason.MomentNotFound);
        }

        var now = timeProvider.GetUtcNow();

        // The other door into publishing, and it has to be here as well as in capture: a Moment
        // captured privately and opened up later is the commonest way a place first becomes
        // public, and D-59 deliberately leaves this change unfrozen by distance.
        //
        // The place is loaded only for this. A Moment turning private again does not clear the
        // point, for the reason PublicLocationPublisher.Publish gives: recomputing it later would
        // be a second sample of the same truth.
        // Null unless this change publishes, which is what makes the publish below unconditional:
        // there is one test of the visibility rather than two that could drift apart.
        MomentLocation? location = null;

        if (visibility == MomentVisibility.Public)
        {
            location = await store.FindLocationAsync(
                userId,
                moment.LocationId,
                cancellationToken);

            // **Refused before the Moment is touched** (D-84, option B). Checking after the
            // visibility had been set would leave a Moment stored as public with no point behind
            // it - the one state A-02 forbids - so the order is load, refuse, change, publish.
            if (location is { IsNeverPublic: true })
            {
                return MomentResult<Moment>.Failure(
                    MomentFailureReason.PlaceIsNeverPublic,
                    "This place is marked never public. Change that first to put this Moment on "
                        + "Globe.");
            }
        }

        try
        {
            moment.ChangeVisibility(visibility, now);
        }
        catch (DomainException exception)
        {
            return Invalid<Moment>(exception);
        }

        if (location is not null)
        {
            publicLocations.Publish(location, now);
        }

        await store.SaveChangesAsync(cancellationToken);

        return MomentResult<Moment>.Success(moment);
    }

    /// <summary>
    /// Marks the place a Moment belongs to as never-public, or withdraws that (D-84, option B).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Addressed by a Moment and applied to a place</strong>, which is the one awkward
    /// thing about this operation and is deliberate. Every route in this product is addressed by
    /// the device-generated Moment identifier, and a place has no identifier a device can quote -
    /// the anchor's own identifier is server-generated and never leaves the server. So the client
    /// names a Moment it holds, and the server resolves the place from it.
    /// </para>
    /// <para>
    /// <strong>Marking makes every Moment at the place private, and that is the feature.</strong>
    /// A user reaching for this at a place they have already published from is asking for the
    /// place to come off Globe, and raising a flag that only governs future publishes would leave
    /// it exactly where it was. The published point itself survives - it has to (D-73) - but Globe
    /// draws a place only where something public stands at it, so a place with nothing public at it
    /// is absent from the map. What the user cannot be given is the point's deletion, and the
    /// client says so rather than implying otherwise.
    /// </para>
    /// <para>
    /// <strong>Withdrawing it publishes nothing.</strong> Clearing the flag restores the ability to
    /// make a Moment here public; it does not make one public, and nothing that was made private by
    /// the marking is put back. Restoring the previous visibilities would mean storing them, which
    /// is a record of what a user used to share, kept for a convenience nobody asked for.
    /// </para>
    /// </remarks>
    public async Task<MomentResult<Moment>> SetPlaceNeverPublicAsync(
        Guid userId,
        string clientMomentId,
        bool neverPublic,
        CancellationToken cancellationToken)
    {
        var moment = await store.FindMomentAsync(userId, clientMomentId, cancellationToken);

        if (moment is null)
        {
            return MomentResult<Moment>.Failure(MomentFailureReason.MomentNotFound);
        }

        var location = await store.FindLocationAsync(
            userId,
            moment.LocationId,
            cancellationToken);

        if (location is null)
        {
            // A Moment whose place cannot be found is a broken row rather than a missing one, and
            // the foreign key makes it impossible - but the alternative to handling it is a null
            // dereference on a privacy control, so it is reported as not-found like any other
            // identifier that resolves to nothing.
            return MomentResult<Moment>.Failure(MomentFailureReason.MomentNotFound);
        }

        var now = timeProvider.GetUtcNow();

        if (neverPublic)
        {
            await MarkPlaceNeverPublicAsync(userId, location, now, cancellationToken);
        }
        else
        {
            location.AllowPublishing(now);
        }

        await store.SaveChangesAsync(cancellationToken);

        // The Moment this was addressed by, which the marking may itself have made private. The
        // client needs that: the control it just used is on a screen showing this Moment's
        // visibility, and returning the row as it stood before the cascade would make the screen
        // disagree with the server until the next refresh.
        return MomentResult<Moment>.Success(moment);
    }

    /// <summary>
    /// The one implementation of what marking a place never-public does.
    /// </summary>
    /// <remarks>
    /// Shared by the capture form and the dedicated endpoint, so that the flag means the same
    /// thing however it is raised. Making the Moments private is not a side effect of the flag: it
    /// is the half of the operation the user can actually see, since the flag alone governs only
    /// what happens next.
    /// </remarks>
    private async Task MarkPlaceNeverPublicAsync(
        Guid userId,
        MomentLocation location,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        location.MarkNeverPublic(now);

        var atThisPlace = await store.ListMomentsAtLocationAsync(
            userId,
            location.Id,
            cancellationToken);

        foreach (var other in atThisPlace)
        {
            // OnlyMe rather than EarthMate: the user asked for this place not to be discoverable,
            // and stepping it down one level to a sharing tier they did not choose would be the
            // server answering a question it was not asked. ChangeVisibility is idempotent, so
            // every already-private Moment here is left untouched, timestamp included.
            other.ChangeVisibility(MomentVisibility.OnlyMe, now);
        }
    }

    /// <summary>
    /// Deletes a Moment and its media, wherever the user is.
    /// </summary>
    /// <remarks>
    /// Deletion is never location-checked and never refused: M-07 requires it, and so does any
    /// defensible privacy position. The row goes first and the bytes second, for the reason given
    /// on this type. Deleting a Moment that is already gone is reported as not-found rather than
    /// as a failure the device should keep retrying.
    /// </remarks>
    public async Task<MomentResult<Moment>> DeleteAsync(
        Guid userId,
        string clientMomentId,
        CancellationToken cancellationToken)
    {
        var moment = await store.FindMomentAsync(userId, clientMomentId, cancellationToken);

        if (moment is null)
        {
            return MomentResult<Moment>.Failure(MomentFailureReason.MomentNotFound);
        }

        var now = timeProvider.GetUtcNow();
        var storageKey = moment.Media?.StorageKey;

        if (moment.HasMedia)
        {
            var location = await store.FindLocationAsync(
                userId,
                moment.LocationId,
                cancellationToken);

            // The stored count must fall even though the free tier does not: deleting a Moment
            // gives its slot back, which is what lets a user who filled a place carry on there.
            location?.RegisterMediaRemoved(now);
        }

        store.RemoveMoment(moment);

        await store.SaveChangesAsync(cancellationToken);
        await DiscardAsync(storageKey, cancellationToken);

        logger.LogInformation(
            "Deleted Moment {ClientMomentId} for user {UserId}.",
            clientMomentId,
            userId);

        return MomentResult<Moment>.Success(moment);
    }

    /// <summary>
    /// Opens a Moment's media for serving, having established that it belongs to this user.
    /// </summary>
    /// <remarks>
    /// Media is never served from a static path (D-53): it is read through here, after the query
    /// has already scoped it to its owner. A row pointing at bytes that are not there is reported
    /// as not-found and logged as an error, because it is one.
    /// </remarks>
    public async Task<MomentResult<OpenedMedia>> OpenMediaAsync(
        Guid userId,
        string clientMomentId,
        CancellationToken cancellationToken)
    {
        var moment = await store.FindMomentAsync(userId, clientMomentId, cancellationToken);

        if (moment?.Media is not { } asset)
        {
            return MomentResult<OpenedMedia>.Failure(MomentFailureReason.MomentNotFound);
        }

        var content = await mediaStore.OpenReadAsync(asset.StorageKey, cancellationToken);

        if (content is null)
        {
            logger.LogError(
                "Moment {ClientMomentId} points at media that is not in storage.",
                clientMomentId);

            return MomentResult<OpenedMedia>.Failure(MomentFailureReason.MomentNotFound);
        }

        return MomentResult<OpenedMedia>.Success(
            new OpenedMedia(content, asset.ContentType, asset.ByteSize));
    }

    /// <summary>
    /// The nearest anchor this coordinate belongs to, or null if there is none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The hybrid lookup from D-49, and it lives here rather than in a query so that the rule which
    /// hands out free tiers is testable without a database. The grid narrows the search to nine
    /// cells; the <strong>distance decides</strong>.
    /// </para>
    /// <para>
    /// <strong>The nearest, when more than one qualifies.</strong> Two anchors 150 m apart both
    /// cover the ground between them, and a point there is genuinely at both. Picking the nearest
    /// is deterministic and is the one a person would point at; picking the first row returned
    /// would make the answer depend on the query plan.
    /// </para>
    /// </remarks>
    private async Task<MomentLocation?> FindAnchorNearAsync(
        Guid userId,
        double latitude,
        double longitude,
        CancellationToken cancellationToken)
    {
        var cells = GeoGrid.NeighbouringCellKeys(latitude, longitude);

        var candidates = await store.ListLocationsInCellsAsync(userId, cells, cancellationToken);

        return candidates
            .Where(candidate => candidate.IsWithinRadiusOf(latitude, longitude))
            .OrderBy(candidate => Geo.DistanceMeters(
                candidate.Latitude,
                candidate.Longitude,
                latitude,
                longitude))
            .FirstOrDefault();
    }

    /// <summary>A refused operation, carrying the reason and the sentence to show.</summary>
    private sealed record Refusal(MomentFailureReason Reason, string? Message = null);

    /// <summary>A charged upload: either a draft ready to hang on a Moment, or a refusal.</summary>
    private sealed record Charge(MomentMediaDraft? Draft, Refusal? Failure);

    /// <summary>
    /// Applies the allowance, writes the bytes, measures them, and takes the ad if one is owed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The order is the substance of this method, and each step is where it is for a reason:
    /// </para>
    /// <list type="number">
    /// <item><description>The ceiling is applied <strong>first</strong>, because no ad lifts it and
    /// there is no reason to upload a file that cannot be stored.</description></item>
    /// <item><description>The bytes are written and measured <strong>second</strong>, because the
    /// size and a video's duration are the server's own measurements and cannot be known before
    /// the file arrives (D-60).</description></item>
    /// <item><description>The rewarded ad is consumed <strong>last</strong>, so that a video
    /// refused for running over 15 seconds never costs somebody the ad they sat through. The cost
    /// of that order is bandwidth spent on an upload that is then deleted, and it is only paid by
    /// a client that did not ask what the upload would cost first.</description></item>
    /// </list>
    /// <para>
    /// Every refusal after the write deletes what it wrote, so a refused upload leaves nothing on
    /// disk.
    /// </para>
    /// </remarks>
    private async Task<Charge> ChargeAndStoreAsync(
        Guid userId,
        MomentLocation location,
        MomentMediaKind kind,
        Stream content,
        bool isReplacement,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var verdict = isReplacement
            ? location.NextReplacementVerdict()
            : location.NextUploadVerdict();

        if (verdict == MediaUploadVerdict.AtCapacity)
        {
            return new Charge(null, new Refusal(
                MomentFailureReason.AtCapacity,
                "This place already holds the most photos and videos it can. Remove one first."));
        }

        StoredMedia stored;

        try
        {
            stored = await mediaStore.SaveAsync(kind, content, now, cancellationToken);
        }
        catch (MediaTooLargeException exception)
        {
            return new Charge(null, new Refusal(
                MomentFailureReason.MediaTooLarge,
                exception.Message));
        }
        catch (MediaUnreadableException exception)
        {
            return new Charge(null, new Refusal(
                MomentFailureReason.MediaUnreadable,
                exception.Message));
        }

        if (kind == MomentMediaKind.Video)
        {
            if (stored.Duration is not { } duration)
            {
                // A video nobody could measure cannot be held to M-03, so it is refused rather
                // than stored with an unknown length.
                await DiscardAsync(stored.StorageKey, cancellationToken);

                return new Charge(null, new Refusal(
                    MomentFailureReason.MediaUnreadable,
                    "That video could not be read."));
            }

            if (duration > MomentLimits.MaxVideoDuration)
            {
                await DiscardAsync(stored.StorageKey, cancellationToken);

                return new Charge(null, new Refusal(
                    MomentFailureReason.VideoTooLong,
                    $"A video may be at most {MomentLimits.MaxVideoDuration.TotalSeconds:0} " +
                    "seconds long."));
            }
        }

        var adWasVerified = false;

        if (verdict == MediaUploadVerdict.RequiresAd)
        {
            adWasVerified = await adEntitlement.TryConsumeAsync(
                userId,
                location.Id,
                cancellationToken);

            if (!adWasVerified)
            {
                await DiscardAsync(stored.StorageKey, cancellationToken);

                return new Charge(null, new Refusal(
                    MomentFailureReason.RewardedAdRequired,
                    "The free allowance for this place is used up, so this upload needs a " +
                    "rewarded ad."));
            }
        }

        MediaUploadVerdict tier;

        try
        {
            tier = isReplacement
                ? location.RegisterMediaReplacement(adWasVerified, now)
                : location.RegisterMediaUpload(adWasVerified, now);
        }
        catch (DomainException exception)
        {
            // The verdict was computed from these same counters a moment ago, so this is
            // unreachable short of a bug. It is caught rather than left to escape, so that a bug
            // costs an upload instead of leaving a file with nothing pointing at it.
            await DiscardAsync(stored.StorageKey, cancellationToken);

            logger.LogError(
                exception,
                "The allowance was re-checked and disagreed with itself for location {LocationId}.",
                location.Id);

            return new Charge(null, new Refusal(
                MomentFailureReason.InvalidRequest,
                exception.Message));
        }

        return new Charge(
            new MomentMediaDraft(
                kind,
                stored.StorageKey,
                stored.ByteSize,
                stored.Duration,
                tier,
                stored.Orientation),
            null);
    }

    /// <summary>
    /// Applies D-52 to the fix the device reported, if it reported one.
    /// </summary>
    /// <remarks>
    /// A missing fix, an unusable one and one too vague to place the user are all the same answer:
    /// the rule cannot be applied, so the edit is refused. Permitting an edit on a missing fix
    /// would permit it anywhere, which is the rule gone.
    /// </remarks>
    private static Refusal? CheckFix(Moment moment, DeviceFix? currentFix)
    {
        if (currentFix is null)
        {
            return new Refusal(
                MomentFailureReason.CurrentLocationUnknown,
                "Changing a Moment needs to confirm you are still at the place it was captured.");
        }

        return moment.EvaluateEditLocation(
            currentFix.Latitude,
            currentFix.Longitude,
            currentFix.AccuracyMeters) switch
        {
            MomentEditLocationVerdict.Permitted => null,

            MomentEditLocationVerdict.OutsideRadius => new Refusal(
                MomentFailureReason.OutsideMomentRadius,
                "You have left the place this Moment was captured, so it can no longer be " +
                "changed. You can still delete it."),

            MomentEditLocationVerdict.FixTooInaccurate => new Refusal(
                MomentFailureReason.CurrentLocationUnknown,
                "Your location is not precise enough right now to confirm you are still at this " +
                "place."),

            _ => new Refusal(
                MomentFailureReason.CurrentLocationUnknown,
                "Changing a Moment needs a usable current location."),
        };
    }

    /// <summary>
    /// Absent text is absent; present text is validated.
    /// </summary>
    /// <remarks>
    /// Blank is treated as absent rather than as an error, because a photo Moment with no caption
    /// sends an empty field. Text that is present but unacceptable - too long, or nothing but
    /// control characters - throws, because that is a user who typed something and needs telling.
    /// </remarks>
    private static MomentText? ParseText(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : MomentText.Create(text);

    private static MomentResult<TValue> Invalid<TValue>(DomainException exception)
        where TValue : class =>
        MomentResult<TValue>.Failure(MomentFailureReason.InvalidRequest, exception.Message);

    private static MomentAllowance Describe(MomentLocation location) => new(
        location.Id,
        location.NextUploadVerdict(),
        location.NextReplacementVerdict(),
        location.FreeUploadsRemaining,
        location.StoredMediaCount,
        location.CapacityRemaining);

    /// <summary>
    /// Deletes bytes nothing points at, without letting the cleanup become the failure.
    /// </summary>
    /// <remarks>
    /// Every caller is already on a path where something has gone wrong or something has been
    /// removed. A cleanup that threw would replace a clear refusal with an unclear error and would
    /// leave the caller's own outcome unreported, so a failure here is logged and the orphaned file
    /// is left for a sweep to find.
    /// </remarks>
    private async Task DiscardAsync(string? storageKey, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(storageKey))
        {
            return;
        }

        try
        {
            await mediaStore.DeleteAsync(storageKey, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Failed to delete media that nothing points at any more.");
        }
    }
}
