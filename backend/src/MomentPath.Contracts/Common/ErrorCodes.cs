namespace MomentPath.Contracts.Common;

/// <summary>
/// The stable error codes returned by the Moment Path API.
/// <para>
/// These strings are part of the public API contract. Clients branch on them, so a code may be
/// added but never renamed or repurposed. Human-readable messages may change freely; codes may
/// not. Error messages are for diagnostics and are not assumed to be user-presentable text.
/// </para>
/// </summary>
public static class ErrorCodes
{
    // Request-shape problems.
    public const string ValidationFailed = "validation_failed";
    public const string MalformedRequest = "malformed_request";
    public const string UnsupportedApiVersion = "unsupported_api_version";

    // Authentication and authorisation.
    public const string Unauthenticated = "unauthenticated";
    public const string SessionExpired = "session_expired";
    public const string SessionRevoked = "session_revoked";
    public const string Forbidden = "forbidden";

    // Resources.
    public const string NotFound = "not_found";
    public const string Conflict = "conflict";

    // Throttling.
    public const string RateLimited = "rate_limited";

    // Server side.
    public const string InternalError = "internal_error";
    public const string DependencyUnavailable = "dependency_unavailable";

    // Moment capture, from Phase 5.
    //
    // These exist because the client has to do something different for each of them, and a single
    // "conflict" would make that impossible. Needing an ad opens an ad; being at capacity offers a
    // swap; having walked away from the place explains why the edit button did nothing; a file too
    // long to store asks for a shorter one. A product that returned one code for all four would
    // have to guess, and it would guess wrong in front of the user.

    /// <summary>The free tier here is spent: this upload needs a rewarded ad (D-49).</summary>
    public const string RewardedAdRequired = "rewarded_ad_required";

    /// <summary>Five files are already stored at this place. No ad lifts that (D-49).</summary>
    public const string MediaLimitReached = "media_limit_reached";

    /// <summary>The user has left the Moment's 100 m radius, so it is frozen to deletion (D-52).</summary>
    public const string OutsideMomentRadius = "outside_moment_radius";

    /// <summary>
    /// The place is marked never public, so nothing at it may be published (D-84, option B).
    /// </summary>
    /// <remarks>
    /// Its own code because the client's repair is specific and is not the user's to guess: the
    /// never-public control has to be withdrawn before the visibility control will take. A generic
    /// <c>forbidden</c> would leave the app saying "not allowed" next to a switch that would allow
    /// it.
    /// </remarks>
    public const string PlaceNeverPublic = "place_never_public";

    /// <summary>Where the user is now could not be established well enough to apply D-52.</summary>
    public const string CurrentLocationUnknown = "current_location_unknown";

    /// <summary>Not a format this product accepts: JPEG photos and MP4 video (D-60).</summary>
    public const string UnsupportedMediaType = "unsupported_media_type";

    /// <summary>Over the size ceiling for its kind.</summary>
    public const string MediaTooLarge = "media_too_large";

    /// <summary>
    /// The bytes were not the format they claimed to be, or a video's length could not be read.
    /// </summary>
    public const string MediaUnreadable = "media_unreadable";

    /// <summary>A video longer than 15 seconds, measured from the file itself (M-03).</summary>
    public const string VideoTooLong = "video_too_long";
}
