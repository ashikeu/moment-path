using MomentPath.Domain.Common;
using MomentPath.Domain.Privacy;
using MomentPath.Domain.Tracking;

namespace MomentPath.Domain.Moments;

/// <summary>What an upload at a location would cost, or why it is refused.</summary>
public enum MediaUploadVerdict
{
    /// <summary>Within the free tier. No ad, no entitlement needed.</summary>
    Free = 1,

    /// <summary>Permitted, but the free tier is spent: a rewarded ad must be verified first.</summary>
    RequiresAd = 2,

    /// <summary>
    /// Refused. The location already holds the maximum stored media, and no ad changes that.
    /// </summary>
    /// <remarks>
    /// The ceiling is the one limit an ad cannot lift. A user at the ceiling must delete something
    /// before uploading again - which is permitted, and the next upload still costs an ad.
    /// </remarks>
    AtCapacity = 3,
}

/// <summary>
/// A place the user has captured Moments at, and the allowance that belongs to it.
/// </summary>
/// <remarks>
/// <para>
/// <strong>This is the thing the photo limits are counted against</strong> (D-49), and it outlives
/// any single Moment. A revisit does not add media to an existing Moment; it creates a new Moment
/// at the same location, drawing on this anchor's allowance. So one anchor commonly has several
/// Moments hanging off it.
/// </para>
/// <para>
/// <strong>Two counters, with deliberately different rules:</strong>
/// </para>
/// <list type="table">
/// <item>
///   <term><see cref="FreeUploadsUsed"/></term>
///   <description>Rises on each of the first uploads here. **Never falls.** Deleting a photo does
///   not refund a free upload, which is what makes "first free limit then ads" hold however often
///   the user returns.</description>
/// </item>
/// <item>
///   <term><see cref="StoredMediaCount"/></term>
///   <description>Rises on every upload and falls on every delete. This is what the ceiling of
///   five applies to, so a user may always delete something and upload again - paying an
///   ad.</description>
/// </item>
/// </list>
/// <para>
/// Counting upload *events* against the ceiling instead would close a place permanently after
/// three replacements, which is a trap a user would only find by falling into it. Counting stored
/// media gives up nothing, because the free tier is spent regardless.
/// </para>
/// <para>
/// <see cref="GridCellKey"/> exists only to make "is there a location near here?" an indexed
/// lookup. Membership is decided by distance, never by the cell - see <see cref="GeoGrid"/>.
/// </para>
/// </remarks>
public sealed class MomentLocation
{
    private MomentLocation()
    {
    }

    private MomentLocation(
        Guid id,
        Guid userId,
        double latitude,
        double longitude,
        string gridCellKey,
        DateTimeOffset now)
    {
        Id = id;
        UserId = userId;
        Latitude = latitude;
        Longitude = longitude;
        GridCellKey = gridCellKey;
        FreeUploadsUsed = 0;
        StoredMediaCount = 0;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>
    /// Where the anchor sits: the coordinates of the first capture that created it.
    /// </summary>
    /// <remarks>
    /// Not re-centred as more captures join. A moving centre would let a sequence of captures walk
    /// the anchor down a street, so that two places 300 m apart end up sharing one allowance
    /// because every step was within 100 m of the last. The anchor is where the user first was, and
    /// it stays there.
    /// </remarks>
    public double Latitude { get; private set; }

    public double Longitude { get; private set; }

    /// <summary>A search hint, not an identity. See <see cref="GeoGrid"/>.</summary>
    public string GridCellKey { get; private set; } = string.Empty;

    /// <summary>Free media uploads consumed here. Never decreases.</summary>
    public int FreeUploadsUsed { get; private set; }

    /// <summary>Media currently stored here. Decreases when media is deleted.</summary>
    public int StoredMediaCount { get; private set; }

    /// <summary>
    /// The approximated latitude Globe may show for this place, or null if it has never published.
    /// </summary>
    /// <remarks>
    /// Null is meaningful: this place has no public Moment, so no point for it has ever been
    /// computed and none should be. A place that has only ever been private leaves no approximated
    /// trace at all, rather than one that exists and happens not to be read - which is the same
    /// reasoning that kept this column out of the Phase 5 schema entirely (D-58).
    /// </remarks>
    public double? PublicLatitude { get; private set; }

    /// <summary>The approximated longitude, or null. Set and frozen with the latitude.</summary>
    public double? PublicLongitude { get; private set; }

    /// <summary>When the public point was computed, or null if it never was.</summary>
    /// <remarks>
    /// Kept because "has this place published?" and "when did it start?" are different questions,
    /// and the second one is what a future secret rotation would have to work from: every point
    /// published before the rotation was derived from the old key.
    /// </remarks>
    public DateTimeOffset? PublicLocationPublishedAt { get; private set; }

    /// <summary>
    /// Whether the user has said this place must never appear on Globe (D-84, option B).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>A standing answer to the first-publish question, stored where the question is
    /// asked.</strong> Option D removed the averaging attack for everybody by publishing one point
    /// per user per privacy cell; this is the other half of the same decision, for the user who
    /// does not want one particular place discoverable at all, whatever a cell does with it. It
    /// stores no new coordinate, because an anchor is already a row - which is the whole reason
    /// option B was cheap enough to approve beside option D.
    /// </para>
    /// <para>
    /// <strong>Enforced by <see cref="PublishPublicLocation"/> itself, not only by its
    /// callers.</strong> A rule checked in the application tier holds until somebody adds a third
    /// publish door; checked here, a place that must never publish cannot acquire a point however
    /// it is reached. The service checks it first so that the user is refused with a reason rather
    /// than an exception, and the two checks are deliberate duplication rather than an oversight.
    /// </para>
    /// <para>
    /// <strong>Reversible, and safely so.</strong> Clearing it lets the place publish again, and
    /// what it publishes then is whatever point it already had - a place that published before the
    /// flag was raised keeps that point for ever (D-73), so no amount of toggling this yields a
    /// second sample of the same truth. What the flag cannot do is withdraw a point: raising it
    /// stops Globe drawing the place by making every Moment there private, and leaves the stored
    /// point exactly where it is.
    /// </para>
    /// </remarks>
    public bool IsNeverPublic { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Whether a public point has been computed for this place.</summary>
    public bool HasPublicLocation => PublicLocationPublishedAt is not null;

    /// <summary>Free uploads still available here, which is zero once the tier is spent.</summary>
    public int FreeUploadsRemaining =>
        Math.Max(0, MomentLimits.FreeMediaUploadsPerLocation - FreeUploadsUsed);

    /// <summary>Stored slots still available, which an ad cannot increase.</summary>
    public int CapacityRemaining =>
        Math.Max(0, MomentLimits.MaxStoredMediaPerLocation - StoredMediaCount);

    public static MomentLocation Create(
        Guid userId,
        double latitude,
        double longitude,
        DateTimeOffset now)
    {
        if (userId == Guid.Empty)
        {
            throw new DomainException("A location must belong to a user.");
        }

        if (!Geo.IsValidLatitude(latitude) || !Geo.IsValidLongitude(longitude))
        {
            throw new DomainException("A location needs a valid coordinate.");
        }

        return new MomentLocation(
            Guid.CreateVersion7(),
            userId,
            latitude,
            longitude,
            GeoGrid.CellKey(latitude, longitude),
            now);
    }

    /// <summary>
    /// Computes this place's public point if it has none, and returns the point either way.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Computed once and then frozen (A-02), and the freezing is the privacy property
    /// rather than a caching decision.</strong> A point recomputed per publish, per request or per
    /// tile would give an observer a fresh sample of the same truth each time, and the mean of
    /// enough samples is the truth. Returning the stored point to the second caller is therefore
    /// not an optimisation; recomputing would be a leak.
    /// </para>
    /// <para>
    /// It follows that this is safe to call on every publish, and is meant to be: the second
    /// Moment made public at a place must get the same point as the first, and the way to guarantee
    /// that is for the caller to have no way of asking for a new one.
    /// </para>
    /// <para>
    /// Called when a Moment here first becomes public, rather than when the place is created. A
    /// place nobody has published from has no business having an approximated location, because the
    /// safest value for a point nothing can read is one that does not exist.
    /// </para>
    /// </remarks>
    public PublicCoordinate PublishPublicLocation(
        ReadOnlySpan<byte> serverSecret,
        DateTimeOffset now)
    {
        // **Before the stored-point shortcut, deliberately.** Checking after it would let a place
        // that published once and was then marked never-public go on reporting its old point to
        // every caller that asks, which is the one thing a user raising this flag is asking the
        // product to stop doing. The point itself is not cleared - it cannot be, and D-73 says why
        // - but nothing here hands it back while the flag stands.
        if (IsNeverPublic)
        {
            throw new DomainException(
                "This place is marked never public, so nothing here can be put on Globe.");
        }

        if (PublicLatitude is { } latitude && PublicLongitude is { } longitude)
        {
            return PublicCoordinate.Round(latitude, longitude);
        }

        // The owner, not this place. Since D-84 the offset is keyed on the user and the privacy
        // cell the place falls in, so every place of one user in one cell publishes one point - and
        // a place's own identity is deliberately not part of it. What is stored here is still
        // per-place and still permanent, so a place published before cells keeps the point it was
        // given.
        var published = PublicLocationProjector.Project(
            serverSecret,
            UserId,
            Latitude,
            Longitude);

        PublicLatitude = published.Latitude;
        PublicLongitude = published.Longitude;
        PublicLocationPublishedAt = now;

        // UpdatedAt deliberately does not move. It tracks the allowance - what has been spent here
        // - and a surface comparing against it to decide whether its counters are stale should not
        // be woken by a place publishing for the first time.
        return published;
    }

    /// <summary>
    /// Says this place must never appear on Globe (D-84, option B).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>It does not clear the published point, and no method here will.</strong> A place
    /// that has already published keeps its point for ever (D-73), because recomputing one later
    /// would be a second sample of the same truth. What raising this achieves for such a place is
    /// that Globe stops drawing it - Globe's query is driven by public Moments and joins to the
    /// point for a coordinate, so a place with nothing public at it is already absent from the map.
    /// Making every Moment there private is therefore the operation that empties the marker, and
    /// it belongs to the service, which is the only tier that can see the other rows.
    /// </para>
    /// <para>
    /// Idempotent: marking a place that is already marked is not an error, because a device
    /// retrying a request it did not hear the answer to must not be told it did something wrong.
    /// </para>
    /// </remarks>
    public void MarkNeverPublic(DateTimeOffset now)
    {
        if (IsNeverPublic)
        {
            return;
        }

        IsNeverPublic = true;

        // UpdatedAt does move here, unlike on a first publish: this is a change to what the place
        // permits rather than to what has been spent at it, and a device deciding whether its copy
        // of this place is stale needs to see it.
        UpdatedAt = now;
    }

    /// <summary>
    /// Withdraws <see cref="MarkNeverPublic"/>, letting Moments here be made public again.
    /// </summary>
    /// <remarks>
    /// <strong>This does not make anything public.</strong> It removes a refusal; every Moment
    /// here stays exactly as private as it was, and a user who wants one on Globe says so with the
    /// visibility control, through the confirmation that publishing a place asks for. A place that
    /// had already published before being marked will then re-use the point it already holds.
    /// </remarks>
    public void AllowPublishing(DateTimeOffset now)
    {
        if (!IsNeverPublic)
        {
            return;
        }

        IsNeverPublic = false;
        UpdatedAt = now;
    }

    /// <summary>Whether a coordinate counts as this same place.</summary>
    /// <remarks>
    /// The actual membership test. Great-circle distance against the radius, with no grid involved:
    /// the grid narrowed the search, and this decides.
    /// </remarks>
    public bool IsWithinRadiusOf(double latitude, double longitude) =>
        Geo.DistanceMeters(Latitude, Longitude, latitude, longitude) <=
        MomentLimits.SameLocationRadiusMeters;

    /// <summary>
    /// What the next media upload here would cost, without changing anything.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="RegisterMediaUpload"/> so a client can be told the price before the
    /// user captures rather than after - the worst moment to discover an upload needs an ad is once
    /// the photo has been taken. The two must agree, which is why the verdict is computed here and
    /// re-checked there rather than being passed in.
    /// </remarks>
    public MediaUploadVerdict NextUploadVerdict()
    {
        if (StoredMediaCount >= MomentLimits.MaxStoredMediaPerLocation)
        {
            return MediaUploadVerdict.AtCapacity;
        }

        return FreeUploadsUsed < MomentLimits.FreeMediaUploadsPerLocation
            ? MediaUploadVerdict.Free
            : MediaUploadVerdict.RequiresAd;
    }

    /// <summary>
    /// Records a media upload here, consuming a free slot if one remains.
    /// </summary>
    /// <param name="adWasVerified">
    /// Whether a rewarded ad has been verified **server-side** for this upload. The approved rules
    /// forbid trusting a client's claim to have watched one, so this is set from a verified
    /// entitlement and never from the request body.
    /// </param>
    /// <returns>Which tier the upload was taken from.</returns>
    public MediaUploadVerdict RegisterMediaUpload(bool adWasVerified, DateTimeOffset now)
    {
        var verdict = NextUploadVerdict();

        if (verdict == MediaUploadVerdict.AtCapacity)
        {
            throw new DomainException(
                "This location already holds the maximum number of photos or videos. " +
                "Remove one before adding another.");
        }

        if (verdict == MediaUploadVerdict.RequiresAd && !adWasVerified)
        {
            throw new DomainException(
                "The free allowance for this location is used up, so this upload needs a " +
                "rewarded ad.");
        }

        if (verdict == MediaUploadVerdict.Free)
        {
            FreeUploadsUsed++;
        }

        StoredMediaCount++;
        UpdatedAt = now;

        return verdict;
    }

    /// <summary>
    /// What swapping an existing photo or video here would cost.
    /// </summary>
    /// <remarks>
    /// Never <see cref="MediaUploadVerdict.AtCapacity"/>, and that is the whole reason this is
    /// separate from <see cref="NextUploadVerdict"/>: a replacement gives a slot back before it
    /// takes one, so the ceiling cannot be in the way. A user holding five photos at a place may
    /// always swap one - behind an ad - and <see cref="NextUploadVerdict"/> would tell them
    /// otherwise.
    /// </remarks>
    public MediaUploadVerdict NextReplacementVerdict() =>
        FreeUploadsUsed < MomentLimits.FreeMediaUploadsPerLocation
            ? MediaUploadVerdict.Free
            : MediaUploadVerdict.RequiresAd;

    /// <summary>
    /// Records one stored photo or video being swapped for another (D-52).
    /// </summary>
    /// <remarks>
    /// <para>
    /// One method rather than a call to <see cref="RegisterMediaRemoved"/> followed by a call to
    /// <see cref="RegisterMediaUpload"/>, because the order of those two is load-bearing: removing
    /// first frees the slot the upload needs, and doing it the other way round refuses a
    /// replacement at the ceiling. A caller cannot get the order wrong if there is no order to get
    /// wrong.
    /// </para>
    /// <para>
    /// It draws on the same allowance as any other upload, so a replacement is free while the free
    /// tier lasts and costs an ad afterwards. <strong>That is a reading of D-52</strong>, whose
    /// wording attaches an ad to a reupload without saying what happens to someone who replaces
    /// their first photo before the two free uploads are spent; the decision's own gloss - "under
    /// the same allowance as a new upload" - is what it is read against. See I-33.
    /// </para>
    /// </remarks>
    public MediaUploadVerdict RegisterMediaReplacement(bool adWasVerified, DateTimeOffset now)
    {
        if (StoredMediaCount == 0)
        {
            throw new DomainException("This location holds no media to replace.");
        }

        var verdict = NextReplacementVerdict();

        if (verdict == MediaUploadVerdict.RequiresAd && !adWasVerified)
        {
            throw new DomainException(
                "The free allowance for this location is used up, so replacing this needs a " +
                "rewarded ad.");
        }

        if (verdict == MediaUploadVerdict.Free)
        {
            FreeUploadsUsed++;
        }

        // The two counters move in opposite directions and cancel: the stored count is unchanged
        // because one file replaced one file, while the free tier is spent because an upload
        // happened. That asymmetry is D-49's rule, not an oversight.
        UpdatedAt = now;

        return verdict;
    }

    /// <summary>
    /// Records media being deleted from here, freeing a stored slot.
    /// </summary>
    /// <remarks>
    /// Frees capacity and <strong>deliberately does not refund a free upload</strong>. That is the
    /// rule the user stated directly: cross the free limit, remove a photo, reupload, and the
    /// reupload costs an ad. Refunding would make the free tier renewable by deleting, which would
    /// make it unlimited.
    /// </remarks>
    public void RegisterMediaRemoved(DateTimeOffset now)
    {
        if (StoredMediaCount == 0)
        {
            throw new DomainException("This location holds no media to remove.");
        }

        StoredMediaCount--;
        UpdatedAt = now;
    }
}
