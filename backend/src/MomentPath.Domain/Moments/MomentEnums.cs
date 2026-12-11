namespace MomentPath.Domain.Moments;

/// <summary>
/// Who may see a Moment.
/// </summary>
/// <remarks>
/// <para>
/// One of the three approved product rules on privacy, and the only one of them that is a stored
/// field: every Moment is Public/Globe, Only Earth Mate, or Only Me. The other two - that a public
/// coordinate is approximated to roughly a kilometre, and that enforcement is server-side across
/// every surface - are consequences of this value rather than values of their own.
/// </para>
/// <para>
/// The numbers are explicit and ordered from least to most exposed, so a future "at most this
/// audience" check can compare them. They are persisted, so they may never be renumbered.
/// </para>
/// </remarks>
public enum MomentVisibility
{
    /// <summary>
    /// The owner, and nobody else. The default for a new Moment.
    /// </summary>
    /// <remarks>
    /// The default is the most private option because a capture flow that defaults to public
    /// publishes a user's exact whereabouts the first time they do not read a screen.
    /// </remarks>
    OnlyMe = 1,

    /// <summary>Earth Mates with an accepted mutual relationship.</summary>
    EarthMate = 2,

    /// <summary>
    /// Globe and every other public surface, with the location degraded to roughly a kilometre.
    /// </summary>
    /// <remarks>
    /// Setting this is the only thing in the product that makes a user's whereabouts visible to a
    /// stranger. The degradation is not optional and not configurable, and it is computed once and
    /// stored (A-02) so that repeated reads cannot be averaged back to the true point.
    /// </remarks>
    Public = 3,
}

/// <summary>
/// Which kind of media a Moment carries.
/// </summary>
/// <remarks>
/// There are two, and there is deliberately no "other". Both come from the app's own camera
/// (M-01, D-50), so the set of things that can arrive is the set of things that camera produces.
/// A third member would mean something was imported.
/// </remarks>
public enum MomentMediaKind
{
    Photo = 1,

    /// <summary>A recording of at most <see cref="MomentLimits.MaxVideoDuration"/> (M-03).</summary>
    Video = 2,
}
