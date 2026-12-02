using MomentPath.Domain.Common;

namespace MomentPath.Domain.Tracking;

/// <summary>
/// A stretch of a journey with no location data, stored as a row of its own.
/// <para>
/// The approved product rules state that tracking gaps are shown as gaps and never bridged.
/// That is only possible if a gap is a record rather than an inference: absent rows cannot be
/// told apart from rows that have not synchronised yet, and a renderer that joins the points
/// either side of a missing hour draws a straight line the user never walked.
/// </para>
/// <para>
/// A gap may be open. The device creates it the moment it notices recording has stopped
/// producing fixes and closes it when fixes return, so a gap that is still in progress is
/// represented honestly as one with no end.
/// </para>
/// </summary>
public sealed class TrackingGap
{
    private TrackingGap()
    {
    }

    private TrackingGap(
        Guid id,
        Guid journeyId,
        Guid userId,
        string clientGapId,
        DateTimeOffset startedAt,
        DateTimeOffset? endedAt,
        TrackingGapReason reason,
        DateTimeOffset receivedAt)
    {
        Id = id;
        JourneyId = journeyId;
        UserId = userId;
        ClientGapId = clientGapId;
        StartedAt = startedAt;
        EndedAt = endedAt;
        Reason = reason;
        ReceivedAt = receivedAt;
    }

    public Guid Id { get; private set; }

    public Guid JourneyId { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>Device-generated, unique per user, so re-sending a gap updates it in place.</summary>
    public string ClientGapId { get; private set; } = string.Empty;

    public DateTimeOffset StartedAt { get; private set; }

    /// <summary>Null while the gap is still open.</summary>
    public DateTimeOffset? EndedAt { get; private set; }

    public TrackingGapReason Reason { get; private set; }

    public DateTimeOffset ReceivedAt { get; private set; }

    public Journey? Journey { get; private set; }

    public bool IsOpen => EndedAt is null;

    public TimeSpan? Duration => EndedAt is { } endedAt ? endedAt - StartedAt : null;

    public static TrackingGap Create(
        Guid journeyId,
        Guid userId,
        string clientGapId,
        DateTimeOffset startedAt,
        DateTimeOffset? endedAt,
        TrackingGapReason reason,
        DateTimeOffset receivedAt)
    {
        if (journeyId == Guid.Empty)
        {
            throw new DomainException("A tracking gap must belong to a journey.");
        }

        if (userId == Guid.Empty)
        {
            throw new DomainException("A tracking gap must belong to a user.");
        }

        var clientId = Journey.NormaliseClientId(clientGapId, "gap");

        if (endedAt is { } end && end < startedAt)
        {
            throw new DomainException("A tracking gap cannot end before it started.");
        }

        return new TrackingGap(
            Guid.CreateVersion7(),
            journeyId,
            userId,
            clientId,
            startedAt,
            endedAt,
            reason,
            receivedAt);
    }

    /// <summary>
    /// Closes an open gap.
    /// </summary>
    /// <remarks>
    /// Re-closing a closed gap keeps the earlier end time. The device may re-send a gap it has
    /// already synchronised, and a retry must not stretch a gap that is already recorded.
    /// </remarks>
    public void Close(DateTimeOffset endedAt)
    {
        if (EndedAt is not null)
        {
            return;
        }

        if (endedAt < StartedAt)
        {
            throw new DomainException("A tracking gap cannot end before it started.");
        }

        EndedAt = endedAt;
    }

    /// <summary>
    /// Replaces <see cref="TrackingGapReason.Unknown"/> with a known reason.
    /// </summary>
    /// <remarks>
    /// Only ever narrows uncertainty. A gap first detected as unexplained can later be
    /// attributed to a revoked permission, but a known reason is never overwritten by another
    /// one, because that would quietly rewrite what the user was told.
    /// </remarks>
    public void ClarifyReason(TrackingGapReason reason)
    {
        if (Reason == TrackingGapReason.Unknown && reason != TrackingGapReason.Unknown)
        {
            Reason = reason;
        }
    }
}
