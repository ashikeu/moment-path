using MomentPath.Domain.Common;
using MomentPath.Domain.Tracking;

namespace MomentPath.Domain.Moments;

/// <summary>
/// Newly stored bytes, waiting to be hung on a Moment.
/// </summary>
/// <remarks>
/// <para>
/// Exists so that a Moment and its asset can be created in one call, which is what makes "a
/// Moment carries text or media" an invariant checked at creation rather than a rule someone has
/// to remember to check afterwards. The asset itself needs the Moment's identifier, which does
/// not exist until the Moment does, so the bytes arrive as a draft and the Moment builds the row.
/// </para>
/// <para>
/// <strong><see cref="Orientation"/> has deliberately no default.</strong> It had one for about an
/// hour, and in that hour the service dropped it: the call site simply did not pass it, compiled
/// cleanly, and stored every photograph as "no rotation". A sideways photograph is not an error
/// anything can detect, so the only moment this is catchable is at compile time.
/// </para>
/// </remarks>
public sealed record MomentMediaDraft(
    MomentMediaKind Kind,
    string StorageKey,
    long ByteSize,
    TimeSpan? Duration,
    MediaUploadVerdict UploadTier,
    MediaOrientation Orientation);

/// <summary>Whether where the user is now permits editing a Moment, and if not, why not.</summary>
/// <remarks>
/// Four outcomes rather than a boolean, because each one needs a different sentence said to the
/// user: one is "walk back", one is "we cannot tell where you are precisely enough", and one is a
/// bug. A boolean would collapse them into "no".
/// </remarks>
public enum MomentEditLocationVerdict
{
    /// <summary>The user is inside the Moment's radius, with a fix good enough to prove it.</summary>
    Permitted = 1,

    /// <summary>The coordinates or the accuracy were not usable numbers at all.</summary>
    InvalidFix = 2,

    /// <summary>
    /// A real fix, too vague to place the user inside a 100 m circle.
    /// </summary>
    /// <remarks>
    /// A fix accurate to 400 m cannot establish presence within 100 m, however close its
    /// coordinates happen to be. Accepting it would make the rule enforceable only against users
    /// whose phones happen to know where they are.
    /// </remarks>
    FixTooInaccurate = 3,

    /// <summary>The user has left. The Moment is frozen to deletion (D-52).</summary>
    OutsideRadius = 4,
}

/// <summary>
/// One occasion at a place: what the user captured, where, and when.
/// </summary>
/// <remarks>
/// <para>
/// A Moment carries <strong>text, or one media asset, or both</strong>, and never neither. It
/// always has a location - a text Moment included (D-52) - and it always has two timestamps: the
/// device's <see cref="CapturedAt"/>, because only the device saw the capture happen, and the
/// server's <see cref="ReceivedAt"/>, because only the server has a clock anyone can trust. Keeping
/// both is M-05, and it is what lets a late sync be told apart from a wrong clock.
/// </para>
/// <para>
/// <strong>The allowance does not live here.</strong> It lives on
/// <see cref="MomentLocation"/>, which outlives any single Moment: several Moments at one place
/// share one budget of five stored media (D-49). A Moment is one occasion drawing on it, which is
/// why a revisit creates a Moment rather than adding to one.
/// </para>
/// <para>
/// <strong>Editing is a function of being there</strong> (D-52). Inside the Moment's 100 m radius
/// the user may rewrite the text and swap the media. Once they have left, the Moment is frozen:
/// they may delete its text or its media, and nothing else. Deletion is never frozen, because
/// deleting is not rewriting, and trapping a user with content they regret is the one outcome no
/// privacy position can defend.
/// </para>
/// <para>
/// <strong>The radius is measured from the Moment, not from the anchor.</strong> The anchor is
/// where the user first captured something nearby, and can be up to 100 m from this Moment; "still
/// at the place" means still where <em>this</em> happened, which is what the user's rule says and
/// the stricter of the two readings.
/// </para>
/// </remarks>
public sealed class Moment
{
    private Moment()
    {
    }

    private Moment(
        Guid id,
        Guid userId,
        Guid locationId,
        string clientMomentId,
        DateTimeOffset capturedAt,
        double latitude,
        double longitude,
        double accuracyMeters,
        bool isMocked,
        MomentVisibility visibility,
        MomentText? text,
        DateTimeOffset receivedAt)
    {
        Id = id;
        UserId = userId;
        LocationId = locationId;
        ClientMomentId = clientMomentId;
        CapturedAt = capturedAt;
        Latitude = latitude;
        Longitude = longitude;
        AccuracyMeters = accuracyMeters;
        IsMocked = isMocked;
        Visibility = visibility;
        SetTextFields(text);
        ReceivedAt = receivedAt;
        CreatedAt = receivedAt;
        UpdatedAt = receivedAt;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>The anchor whose allowance this Moment's media was charged to (D-49).</summary>
    public Guid LocationId { get; private set; }

    /// <summary>
    /// The device-generated identifier, and the public handle.
    /// </summary>
    /// <remarks>
    /// The device makes it before the capture is uploaded, so a capture made offline has an
    /// identity from the moment it exists and a retried upload resolves to the same Moment rather
    /// than a second one. Unique per user, enforced by an index (M-08).
    /// </remarks>
    public string ClientMomentId { get; private set; } = string.Empty;

    /// <summary>
    /// When the user captured it, by the device clock.
    /// </summary>
    /// <remarks>
    /// Never overwritten with server time, because this is the thing the product claims to record.
    /// A timestamp more than <see cref="MomentLimits.MaxCaptureClockSkewAhead"/> ahead of the
    /// server is refused outright rather than corrected - the same rule the raw location tier
    /// applies, for the same reason (AS-04).
    /// </remarks>
    public DateTimeOffset CapturedAt { get; private set; }

    /// <summary>When the server received it. Server time, and the basis of the storage path (D-53).</summary>
    public DateTimeOffset ReceivedAt { get; private set; }

    /// <summary>
    /// Where the capture happened, exactly.
    /// </summary>
    /// <remarks>
    /// Exact, owner-only, and never a member of a contract reachable from a public endpoint
    /// (A-01). A public surface gets a separate, degraded, stored coordinate (A-02) - which does
    /// not exist yet, because no public surface does.
    /// </remarks>
    public double Latitude { get; private set; }

    public double Longitude { get; private set; }

    /// <summary>
    /// How good the fix was when the capture happened.
    /// </summary>
    /// <remarks>
    /// Kept because it is the only thing that says how much the coordinates are worth. A Moment
    /// placed by a 2 km fix is a different claim from one placed by a 5 m fix, and the difference
    /// is invisible once the number is thrown away.
    /// </remarks>
    public double AccuracyMeters { get; private set; }

    /// <summary>
    /// Whether the platform reported the capture fix as coming from a mock provider.
    /// </summary>
    /// <remarks>
    /// Recorded, not acted on. The same stance the raw tier takes: the flag is stored so a claim
    /// can be examined later, and the allowance rules are judged on fairness to honest users rather
    /// than as an anti-fraud boundary (D-49). A determined user with a spoofed GPS defeats any
    /// rule whose input is the device's own coordinates.
    /// </remarks>
    public bool IsMocked { get; private set; }

    public MomentVisibility Visibility { get; private set; }

    /// <summary>The Moment's text, normalised (D-51). Null when it carries only media.</summary>
    public string? Text { get; private set; }

    /// <summary>
    /// The length of <see cref="Text"/> in grapheme clusters, counted as the client counts it.
    /// </summary>
    /// <remarks>
    /// Stored rather than recomputed, because the count is what the limit is expressed in and
    /// because the two implementations that produce it are not guaranteed to agree forever
    /// (D-57, I-32). A stored number is also a record of what was true when the text was accepted.
    /// </remarks>
    public int TextGraphemeLength { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>The one photo or video, if there is one.</summary>
    public MomentAsset? Media { get; private set; }

    public MomentLocation? Location { get; private set; }

    public bool HasText => Text is not null;

    public bool HasMedia => Media is not null;

    /// <summary>
    /// Creates a Moment, with text, media, or both.
    /// </summary>
    /// <param name="text">
    /// Already-validated text. <see cref="MomentText"/> is the only way to make one, so the length
    /// and normalisation rules cannot be skipped by calling this.
    /// </param>
    /// <param name="media">
    /// Bytes already written to storage. Null for a text-only Moment, which is free and outside
    /// the media allowance entirely (D-52).
    /// </param>
    public static Moment Create(
        Guid userId,
        Guid locationId,
        string clientMomentId,
        DateTimeOffset capturedAt,
        double latitude,
        double longitude,
        double accuracyMeters,
        bool isMocked,
        MomentVisibility visibility,
        MomentText? text,
        MomentMediaDraft? media,
        DateTimeOffset receivedAt)
    {
        if (userId == Guid.Empty)
        {
            throw new DomainException("A Moment must belong to a user.");
        }

        if (locationId == Guid.Empty)
        {
            throw new DomainException("A Moment must belong to a location.");
        }

        var clientId = ClientIdentifier.Normalise(clientMomentId, "moment");

        if (!Geo.IsValidLatitude(latitude) || !Geo.IsValidLongitude(longitude))
        {
            throw new DomainException(
                "A Moment must have a latitude within ±90 and a longitude within ±180.");
        }

        if (!double.IsFinite(accuracyMeters) || accuracyMeters < 0)
        {
            throw new DomainException("Accuracy must be a finite, non-negative number of metres.");
        }

        if (!Enum.IsDefined(visibility))
        {
            throw new DomainException("A Moment must have a known visibility.");
        }

        if (capturedAt > receivedAt.Add(MomentLimits.MaxCaptureClockSkewAhead))
        {
            throw new DomainException(
                "A Moment cannot be captured more than 24 hours ahead of server time.");
        }

        // The invariant, checked where both halves are known. A Moment with nothing in it would be
        // a row recording that a user stood somewhere, which is not a memory and is not something
        // the product claims to collect.
        if (text is null && media is null)
        {
            throw new DomainException("A Moment must carry text, a photo or a video.");
        }

        var moment = new Moment(
            Guid.CreateVersion7(),
            userId,
            locationId,
            clientId,
            capturedAt,
            latitude,
            longitude,
            accuracyMeters,
            isMocked,
            visibility,
            text,
            receivedAt);

        if (media is not null)
        {
            moment.Media = MomentAsset.Create(
                moment.Id,
                media.Kind,
                media.StorageKey,
                media.ByteSize,
                media.Duration,
                media.UploadTier,
                media.Orientation,
                receivedAt);
        }

        return moment;
    }

    /// <summary>
    /// Whether a user standing at a given fix may edit this Moment (D-52).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Separate from the methods that edit, so a client can be told whether the editing controls
    /// should be on screen at all rather than discovering it on submit. The mutators re-evaluate
    /// this themselves rather than trusting a verdict passed to them - the same split as
    /// <see cref="MomentLocation.NextUploadVerdict"/>.
    /// </para>
    /// <para>
    /// There is deliberately no overload for "no fix available". A caller with no fix has no
    /// business asking: an edit permitted without a fix is an edit permitted anywhere, which is
    /// exactly the rule being enforced. The absent-fix case is refused one tier up, where the
    /// absence is visible.
    /// </para>
    /// </remarks>
    public MomentEditLocationVerdict EvaluateEditLocation(
        double latitude,
        double longitude,
        double accuracyMeters)
    {
        if (!Geo.IsValidLatitude(latitude) ||
            !Geo.IsValidLongitude(longitude) ||
            !double.IsFinite(accuracyMeters) ||
            accuracyMeters < 0)
        {
            return MomentEditLocationVerdict.InvalidFix;
        }

        if (accuracyMeters > MomentLimits.SameLocationRadiusMeters)
        {
            return MomentEditLocationVerdict.FixTooInaccurate;
        }

        return Geo.DistanceMeters(Latitude, Longitude, latitude, longitude) <=
               MomentLimits.SameLocationRadiusMeters
            ? MomentEditLocationVerdict.Permitted
            : MomentEditLocationVerdict.OutsideRadius;
    }

    /// <summary>
    /// Rewrites the text, which is only allowed while the user is still at the place.
    /// </summary>
    /// <remarks>
    /// Clearing the text is <see cref="RemoveText"/> and not this: removal stays available after
    /// the user has left, and rewriting does not.
    /// </remarks>
    public void EditText(
        MomentText text,
        double latitude,
        double longitude,
        double accuracyMeters,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(text);

        RequireEditableFrom(latitude, longitude, accuracyMeters);

        SetTextFields(text);
        UpdatedAt = now;
    }

    /// <summary>
    /// Deletes the text, which stays available for as long as the Moment exists (D-52).
    /// </summary>
    /// <remarks>
    /// Refused when there is no media, because that would leave a Moment carrying nothing. Deleting
    /// the last thing in a Moment is deleting the Moment, and the user is told to do that instead
    /// of being left with an empty row.
    /// </remarks>
    public void RemoveText(DateTimeOffset now)
    {
        if (!HasText)
        {
            throw new DomainException("This Moment has no text to remove.");
        }

        if (!HasMedia)
        {
            throw new DomainException(
                "That is the only thing in this Moment, so removing it would delete the Moment. " +
                "Delete the Moment instead.");
        }

        SetTextFields(null);
        UpdatedAt = now;
    }

    /// <summary>
    /// Hangs newly stored bytes on this Moment, returning the storage key they displaced.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One method for both adding media to a text Moment and swapping the photo on a media one,
    /// because D-52 treats them identically: both are edits, both are allowed only while the user
    /// is still there, and both are uploads charged against the location's allowance (D-49). The
    /// charge has already happened by the time this is called - the tier on the draft is the
    /// evidence of it.
    /// </para>
    /// <para>
    /// The displaced key is returned rather than deleted, because the domain does not touch disks
    /// and because the old bytes must outlive the commit. See <see cref="MomentAsset.Replace"/>.
    /// </para>
    /// </remarks>
    public string? SetMedia(
        MomentMediaDraft media,
        double latitude,
        double longitude,
        double accuracyMeters,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(media);

        RequireEditableFrom(latitude, longitude, accuracyMeters);

        UpdatedAt = now;

        if (Media is null)
        {
            Media = MomentAsset.Create(
                Id,
                media.Kind,
                media.StorageKey,
                media.ByteSize,
                media.Duration,
                media.UploadTier,
                media.Orientation,
                now);

            return null;
        }

        return Media.Replace(
            media.Kind,
            media.StorageKey,
            media.ByteSize,
            media.Duration,
            media.UploadTier,
            media.Orientation,
            now);
    }

    /// <summary>
    /// Deletes the photo or video, returning the storage key whose bytes must now go.
    /// </summary>
    /// <remarks>
    /// Available wherever the user is (D-52), and refused when there is no text, for the reason
    /// given on <see cref="RemoveText"/>. The caller must also tell the location that a stored slot
    /// has been freed - <see cref="MomentLocation.RegisterMediaRemoved"/> - which frees capacity and
    /// deliberately does not refund the free tier.
    /// </remarks>
    public string RemoveMedia(DateTimeOffset now)
    {
        if (Media is not { } media)
        {
            throw new DomainException("This Moment has no photo or video to remove.");
        }

        if (!HasText)
        {
            throw new DomainException(
                "That is the only thing in this Moment, so removing it would delete the Moment. " +
                "Delete the Moment instead.");
        }

        Media = null;
        UpdatedAt = now;

        return media.StorageKey;
    }

    /// <summary>
    /// Changes who may see the Moment.
    /// </summary>
    /// <remarks>
    /// <strong>Not frozen by D-52, and that is a reading rather than a stated rule (I-34).</strong>
    /// What the user froze is the record - the text and the media - so that nobody can rewrite last
    /// year's Moment into something it was not. Visibility is not part of the record: it is a
    /// privacy control, and a user who shared something and walked away must be able to unshare it
    /// from wherever they are. Freezing that would trap someone with a published Moment they
    /// regret, which is the opposite of what the rule is for.
    /// </remarks>
    public void ChangeVisibility(MomentVisibility visibility, DateTimeOffset now)
    {
        if (!Enum.IsDefined(visibility))
        {
            throw new DomainException("A Moment must have a known visibility.");
        }

        if (Visibility == visibility)
        {
            return;
        }

        Visibility = visibility;
        UpdatedAt = now;
    }

    private void RequireEditableFrom(double latitude, double longitude, double accuracyMeters)
    {
        switch (EvaluateEditLocation(latitude, longitude, accuracyMeters))
        {
            case MomentEditLocationVerdict.Permitted:
                return;

            case MomentEditLocationVerdict.OutsideRadius:
                throw new DomainException(
                    "You have left the place this Moment was captured, so it can no longer be " +
                    "changed. You can still delete it.");

            case MomentEditLocationVerdict.FixTooInaccurate:
                throw new DomainException(
                    "Your location is not precise enough right now to confirm you are still at " +
                    "this place.");

            default:
                throw new DomainException(
                    "Editing a Moment needs a usable current location.");
        }
    }

    private void SetTextFields(MomentText? text)
    {
        Text = text?.Value;
        TextGraphemeLength = text?.GraphemeLength ?? 0;
    }
}
