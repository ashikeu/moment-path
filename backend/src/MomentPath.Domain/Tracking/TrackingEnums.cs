namespace MomentPath.Domain.Tracking;

/// <summary>
/// Where a journey stands.
/// </summary>
/// <remarks>
/// The approved product rules require explicit start, pause, resume and stop, and forbid
/// inventing history. There is deliberately no "auto-started" or "inferred" state: a journey
/// exists because the user turned tracking on.
/// </remarks>
public enum JourneyState
{
    /// <summary>Actively recording.</summary>
    Recording = 1,

    /// <summary>Paused by the user. The journey is still open and can be resumed.</summary>
    Paused = 2,

    /// <summary>Stopped by the user. Terminal: a completed journey never reopens.</summary>
    Completed = 3,
}

/// <summary>
/// Why a stretch of a journey has no location data.
/// </summary>
/// <remarks>
/// Gaps are stored as rows rather than inferred from missing points, so the map can draw a gap
/// as a gap. The reason is kept because the honest message to the user differs sharply between
/// them: a revoked permission is something they can fix, while the operating system killing the
/// service is not.
/// </remarks>
public enum TrackingGapReason
{
    /// <summary>The cause is not known. Used when a gap is detected after the fact.</summary>
    Unknown = 0,

    /// <summary>The user paused recording. A deliberate gap, and not a fault.</summary>
    UserPaused = 1,

    /// <summary>Location permission was revoked or downgraded while recording.</summary>
    PermissionRevoked = 2,

    /// <summary>Device location services were switched off.</summary>
    LocationServicesDisabled = 3,

    /// <summary>The foreground service was stopped by the system, not by the user.</summary>
    ServiceStopped = 4,

    /// <summary>
    /// Recording was running, the app process restarted, and the time in between has no fixes.
    /// Detected at start-up by comparing the last stored fix with the current time.
    /// </summary>
    AppRestarted = 5,

    /// <summary>
    /// The provider delivered nothing for longer than the profile's expected interval allows,
    /// with no other explanation. Typically indoors, in a tunnel, or with no sky view.
    /// </summary>
    NoFixAvailable = 6,
}

/// <summary>
/// Why the device's quality pipeline judged a raw fix unusable for route geometry.
/// </summary>
/// <remarks>
/// Recorded rather than acted on: the raw point is stored either way, exactly as sampled. The
/// three-tier model (A-03) keeps raw data append-only and immutable, so this column is what lets
/// the derived tier filter without anything being destroyed, and what lets a route that looks
/// wrong be explained afterwards.
/// </remarks>
public enum LocationExclusionReason
{
    /// <summary>Reported accuracy was worse than the active profile accepts.</summary>
    LowAccuracy = 1,

    /// <summary>
    /// The implied speed from the previous accepted fix is faster than a person or vehicle
    /// plausibly moves. Characteristic of a provider switching between cell and satellite fixes.
    /// </summary>
    ImplausibleSpeed = 2,

    /// <summary>Timestamp was at or before the previous accepted fix.</summary>
    OutOfOrderTimestamp = 3,

    /// <summary>The platform flagged the fix as coming from a mock location provider.</summary>
    MockLocation = 4,

    /// <summary>Latitude or longitude was outside the valid range.</summary>
    InvalidCoordinate = 5,
}
