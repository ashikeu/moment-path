namespace MomentPath.Domain.Moments;

/// <summary>
/// The approved limits on capturing Moments, in one place.
/// </summary>
/// <remarks>
/// <para>
/// Every one of these is a product rule the user set, not a tuning parameter, and every one is
/// enforced on the server. The approved rules say so explicitly: a client-side limit is a
/// suggestion, and these gate a paid entitlement.
/// </para>
/// <para>
/// They live together because they are read together - the allowance decision needs the radius,
/// the free tier and the ceiling at once - and because a limit that appears in two files
/// eventually disagrees with itself.
/// </para>
/// </remarks>
public static class MomentLimits
{
    /// <summary>
    /// How close two captures must be to count as the same place (D-49).
    /// </summary>
    /// <remarks>
    /// 100 m: tight enough to tell two cafes on one street apart, loose enough to absorb the
    /// error of an urban GPS fix, which is routinely 20-50 m between buildings. A radius below
    /// that would split one visit into several places on accuracy alone.
    /// </remarks>
    public const double SameLocationRadiusMeters = 100;

    /// <summary>
    /// Media uploads at one location that cost nothing.
    /// </summary>
    /// <remarks>
    /// Counted per location and **never refilled** - not per visit, not per day. A revisit creates
    /// a new Moment at the same place and draws on the same spent tier (D-49).
    /// </remarks>
    public const int FreeMediaUploadsPerLocation = 2;

    /// <summary>
    /// The most media a location may hold at once.
    /// </summary>
    /// <remarks>
    /// A ceiling on what is **stored**, not on how many uploads have happened. Deleting a photo
    /// frees a slot, and the next upload still costs an ad because the free tier never refills.
    /// Counting upload events instead would close a place permanently after three replacements -
    /// a trap a user would only discover by falling into it. See D-49.
    /// </remarks>
    public const int MaxStoredMediaPerLocation = 5;

    /// <summary>The longest a video Moment may be (M-03).</summary>
    public static readonly TimeSpan MaxVideoDuration = TimeSpan.FromSeconds(15);

    /// <summary>
    /// The longest text a Moment may carry, in grapheme clusters (D-51).
    /// </summary>
    /// <remarks>
    /// Grapheme clusters, not bytes and not UTF-16 code units. This product is built for Bengali
    /// users: a byte limit would give them roughly a third of the room an English user gets, and
    /// a UTF-16 limit cuts Bengali conjuncts and emoji mid-sequence. See
    /// <see cref="MomentText"/>.
    /// </remarks>
    public const int MaxTextGraphemes = 2_000;

    /// <summary>
    /// How far ahead of the server clock a device's capture time may be.
    /// </summary>
    /// <remarks>
    /// The same window the raw location tier allows, and for the same reason: the capture time is
    /// the device's, because only the device saw the capture happen, and device clocks are not
    /// trustworthy. A wildly future timestamp is refused rather than stored, because it would
    /// place the Moment beyond every future query.
    /// </remarks>
    public static readonly TimeSpan MaxCaptureClockSkewAhead = TimeSpan.FromHours(24);

    public const int ClientIdMaxLength = 64;
}
