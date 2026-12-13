using System.ComponentModel.DataAnnotations;

namespace MomentPath.Application.Moments;

/// <summary>
/// How the two media maintenance passes behave (I-37).
/// </summary>
/// <remarks>
/// Every figure here is engineering's rather than the user's, and says so - the same stance D-60
/// took about the size ceilings. None of them is a product rule, and none should be read as one.
/// </remarks>
public sealed class MediaMaintenanceOptions
{
    public const string SectionName = "MediaMaintenance";

    /// <summary>Whether the passes run at all.</summary>
    /// <remarks>
    /// On by default, because a privacy measure that has to be switched on is a privacy measure
    /// that is off. It exists so that a developer can stop a pass walking a real media library on
    /// a laptop, and so that the test suite can own the schedule rather than race it.
    /// </remarks>
    public bool Enabled { get; set; } = true;

    /// <summary>How long after starting up the first pass waits.</summary>
    /// <remarks>
    /// Long enough that a server restarting under load is serving requests before it starts reading
    /// and rewriting files. A pass is maintenance; it never wins a race against traffic.
    /// </remarks>
    [Range(typeof(TimeSpan), "00:00:00", "24:00:00")]
    public TimeSpan StartupDelay { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>How long between passes.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "7.00:00:00")]
    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(6);

    /// <summary>How many assets one stripping batch takes.</summary>
    /// <remarks>
    /// Small enough that a pass can be stopped promptly and that a failure costs little, large
    /// enough that the backlog is not drained one database round trip at a time.
    /// </remarks>
    [Range(1, 1000)]
    public int StrippingBatchSize { get; set; } = 50;

    /// <summary>
    /// How old a file with no row must be before the sweep will call it an orphan.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>This is the only thing standing between the sweep and somebody's photograph.</strong>
    /// A file is written before the row that points at it is committed - deliberately, because the
    /// reverse would mean a row that promises bytes nobody wrote (D-63) - so during every upload
    /// there is a window in which a file on this disk has no row and is not an orphan. A sweep
    /// without an age test would eventually delete one of those.
    /// </para>
    /// <para>
    /// An hour by default, which is orders of magnitude longer than the window it covers. The
    /// cost of being generous is that an orphan survives an hour longer than it had to; the cost of
    /// being tight is deleting a photograph somebody is in the middle of uploading. Those are not
    /// comparable, so the figure is not a compromise between them.
    /// </para>
    /// </remarks>
    [Range(typeof(TimeSpan), "00:05:00", "30.00:00:00")]
    public TimeSpan OrphanGracePeriod { get; set; } = TimeSpan.FromHours(1);
}
