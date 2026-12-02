using MomentPath.Domain.Common;

namespace MomentPath.Domain.Tracking;

/// <summary>
/// One recorded journey: the unit the user starts, pauses, resumes and stops.
/// <para>
/// A journey is created by the device, not by the server. The device generates
/// <see cref="ClientJourneyId"/> before it has any network connection, so recording begins
/// offline and the server learns about the journey whenever the outbox drains. Every operation
/// is addressed by that identifier and is idempotent, because the queue retries and cannot tell
/// an ambiguous failure from a lost response.
/// </para>
/// <para>
/// <see cref="DistanceMeters"/> is an accumulating approximation, not an authority: it counts
/// only fixes that arrive in time order after the previous one. Points that sync late, out of
/// order, do not contribute. The authoritative route length is computed from the raw points when
/// the derived geometry tier is built, which is one of the reasons the raw tier is append-only.
/// </para>
/// </summary>
public sealed class Journey
{
    public const int ClientIdMaxLength = 64;
    public const int ProfileNameMaxLength = 32;

    /// <summary>
    /// How long after a journey was stopped its own points may still arrive.
    /// </summary>
    /// <remarks>
    /// Needed because the outbox is not ordered by success. If a batch of points fails and the
    /// stop call then succeeds, those points arrive after the journey is closed. Refusing them
    /// would park real recorded data in a permanently failed queue entry, so a bounded window is
    /// allowed and anything past it is reported back as rejected rather than silently dropped.
    /// </remarks>
    public static readonly TimeSpan LatePointGrace = TimeSpan.FromMinutes(15);

    private Journey()
    {
    }

    private Journey(
        Guid id,
        Guid userId,
        string clientJourneyId,
        string profileName,
        DateTimeOffset startedAt,
        DateTimeOffset now)
    {
        Id = id;
        UserId = userId;
        ClientJourneyId = clientJourneyId;
        ProfileName = profileName;
        StartedAt = startedAt;
        State = JourneyState.Recording;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>The device-generated identifier. Unique per user, and the public handle.</summary>
    public string ClientJourneyId { get; private set; } = string.Empty;

    /// <summary>
    /// Which tracking profile was active. Stored because route detail is a consequence of the
    /// sampling settings, so a sparse-looking journey can be explained rather than guessed at.
    /// </summary>
    public string ProfileName { get; private set; } = string.Empty;

    /// <summary>When the user started recording, by the device clock.</summary>
    public DateTimeOffset StartedAt { get; private set; }

    /// <summary>When the user stopped recording. Null while the journey is open.</summary>
    public DateTimeOffset? EndedAt { get; private set; }

    public JourneyState State { get; private set; }

    /// <summary>Every raw point stored for this journey, including excluded ones.</summary>
    public int PointCount { get; private set; }

    /// <summary>Points the quality pipeline accepted for route geometry.</summary>
    public int AcceptedPointCount { get; private set; }

    public int GapCount { get; private set; }

    /// <summary>Running approximate route length. See the remarks on this type.</summary>
    public double DistanceMeters { get; private set; }

    /// <summary>Recorded time of the newest accepted fix, used to accumulate distance in order.</summary>
    public DateTimeOffset? LastAcceptedAt { get; private set; }

    public double? LastAcceptedLatitude { get; private set; }

    public double? LastAcceptedLongitude { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public bool IsOpen => State is JourneyState.Recording or JourneyState.Paused;

    public static Journey Start(
        Guid userId,
        string clientJourneyId,
        string profileName,
        DateTimeOffset startedAt,
        DateTimeOffset now)
    {
        if (userId == Guid.Empty)
        {
            throw new DomainException("A journey must belong to a user.");
        }

        var clientId = NormaliseClientId(clientJourneyId, "journey");
        var profile = (profileName ?? string.Empty).Trim();

        if (profile.Length == 0)
        {
            throw new DomainException("A journey must record which tracking profile was active.");
        }

        if (profile.Length > ProfileNameMaxLength)
        {
            throw new DomainException("The tracking profile name is too long.");
        }

        return new Journey(Guid.CreateVersion7(), userId, clientId, profile, startedAt, now);
    }

    /// <summary>
    /// Validates a device-generated identifier.
    /// </summary>
    /// <remarks>
    /// These identifiers appear in URLs and in a unique index, so the character set is restricted
    /// rather than trusted. Letters, digits, hyphen and underscore cover a GUID in any format and
    /// nothing else.
    /// </remarks>
    public static string NormaliseClientId(string? value, string what)
    {
        var trimmed = (value ?? string.Empty).Trim();

        if (trimmed.Length == 0)
        {
            throw new DomainException($"A client {what} identifier is required.");
        }

        if (trimmed.Length > ClientIdMaxLength)
        {
            throw new DomainException(
                $"A client {what} identifier may not exceed {ClientIdMaxLength} characters.");
        }

        foreach (var character in trimmed)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '-' && character != '_')
            {
                throw new DomainException(
                    $"A client {what} identifier may contain only letters, digits, hyphens and " +
                    "underscores.");
            }
        }

        return trimmed;
    }

    /// <summary>
    /// Pauses recording. Pausing an already-paused journey is a no-op rather than an error,
    /// because the device retries this call and must not be punished for a lost response.
    /// </summary>
    public void Pause(DateTimeOffset now)
    {
        if (State == JourneyState.Paused)
        {
            return;
        }

        RequireOpen("be paused");

        State = JourneyState.Paused;
        UpdatedAt = now;
    }

    /// <summary>Resumes recording. Resuming a recording journey is a no-op, for the same reason.</summary>
    public void Resume(DateTimeOffset now)
    {
        if (State == JourneyState.Recording)
        {
            return;
        }

        RequireOpen("be resumed");

        State = JourneyState.Recording;
        UpdatedAt = now;
    }

    /// <summary>
    /// Stops recording, permanently.
    /// </summary>
    /// <remarks>
    /// Idempotent: completing an already-completed journey keeps the original end time instead of
    /// moving it. A retry must not rewrite when the user actually stopped.
    /// </remarks>
    public void Complete(DateTimeOffset endedAt, DateTimeOffset now)
    {
        if (State == JourneyState.Completed)
        {
            return;
        }

        if (endedAt < StartedAt)
        {
            throw new DomainException("A journey cannot end before it started.");
        }

        State = JourneyState.Completed;
        EndedAt = endedAt;
        UpdatedAt = now;
    }

    /// <summary>
    /// True when a point recorded at <paramref name="recordedAt"/> still belongs to this journey.
    /// </summary>
    public bool AcceptsPointRecordedAt(DateTimeOffset recordedAt)
    {
        if (recordedAt < StartedAt)
        {
            return false;
        }

        if (State != JourneyState.Completed)
        {
            return true;
        }

        return EndedAt is null || recordedAt <= EndedAt.Value.Add(LatePointGrace);
    }

    /// <summary>
    /// Records that a raw point was stored, and accumulates distance when the point is both
    /// accepted and newer than the last accepted one.
    /// </summary>
    public void RegisterStoredPoint(
        DateTimeOffset recordedAt,
        double latitude,
        double longitude,
        bool isAccepted,
        DateTimeOffset now)
    {
        PointCount++;
        UpdatedAt = now;

        if (!isAccepted)
        {
            return;
        }

        AcceptedPointCount++;

        if (LastAcceptedAt is { } lastAcceptedAt && recordedAt <= lastAcceptedAt)
        {
            // A late arrival. Counted, but it cannot extend a running total without reordering
            // the whole journey, which is the derived tier's job.
            return;
        }

        if (LastAcceptedLatitude is { } previousLatitude &&
            LastAcceptedLongitude is { } previousLongitude)
        {
            DistanceMeters += Geo.DistanceMeters(
                previousLatitude,
                previousLongitude,
                latitude,
                longitude);
        }

        LastAcceptedAt = recordedAt;
        LastAcceptedLatitude = latitude;
        LastAcceptedLongitude = longitude;
    }

    public void RegisterStoredGap(DateTimeOffset now)
    {
        GapCount++;
        UpdatedAt = now;
    }

    private void RequireOpen(string operation)
    {
        if (State == JourneyState.Completed)
        {
            throw new DomainException($"A completed journey cannot {operation}.");
        }
    }
}
