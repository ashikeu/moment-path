using MomentPath.Domain.Common;

namespace MomentPath.Domain.Users;

/// <summary>
/// An application session issued by Moment Path itself, never by Google.
/// <para>
/// A Google ID token is consumed exactly once, at exchange time, and is never used as a
/// session token. This entity stores only the <em>hash</em> of the refresh token: the token
/// itself exists only in the response that issued it and on the device. A database disclosure
/// therefore does not yield usable refresh tokens.
/// </para>
/// <para>
/// Rotation is tracked through <see cref="ReplacedBySessionId"/>. If a refresh token that has
/// already been replaced is presented again, that is evidence of theft or replay, and the
/// whole rotation chain can be revoked rather than merely rejecting the request.
/// </para>
/// <para>
/// No IP address is recorded. The approved specification requires minimising personal data,
/// and an optional device label is sufficient for the user-facing session management that a
/// later phase may add.
/// </para>
/// </summary>
public sealed class UserSession
{
    public const int DeviceLabelMaxLength = 120;
    public const int RefreshTokenHashLength = 32; // SHA-256

    private UserSession()
    {
    }

    private UserSession(
        Guid id,
        Guid userId,
        byte[] refreshTokenHash,
        string? deviceLabel,
        DateTimeOffset createdAt,
        DateTimeOffset expiresAt)
    {
        Id = id;
        UserId = userId;
        RefreshTokenHash = refreshTokenHash;
        DeviceLabel = deviceLabel;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>SHA-256 hash of the refresh token. The token itself is never stored.</summary>
    public byte[] RefreshTokenHash { get; private set; } = [];

    public string? DeviceLabel { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    /// <summary>Set when this session's refresh token has been rotated into a new session.</summary>
    public Guid? ReplacedBySessionId { get; private set; }

    public User? User { get; private set; }

    public static UserSession Issue(
        Guid userId,
        byte[] refreshTokenHash,
        string? deviceLabel,
        DateTimeOffset now,
        TimeSpan lifetime)
    {
        if (userId == Guid.Empty)
        {
            throw new DomainException("A session must belong to a user.");
        }

        ArgumentNullException.ThrowIfNull(refreshTokenHash);

        if (refreshTokenHash.Length != RefreshTokenHashLength)
        {
            throw new DomainException(
                $"A refresh token hash must be exactly {RefreshTokenHashLength} bytes (SHA-256).");
        }

        if (lifetime <= TimeSpan.Zero)
        {
            throw new DomainException("A session lifetime must be positive.");
        }

        var label = string.IsNullOrWhiteSpace(deviceLabel) ? null : deviceLabel.Trim();

        if (label is { Length: > DeviceLabelMaxLength })
        {
            label = label[..DeviceLabelMaxLength];
        }

        return new UserSession(
            Guid.CreateVersion7(),
            userId,
            refreshTokenHash,
            label,
            now,
            now.Add(lifetime));
    }

    public bool IsActiveAt(DateTimeOffset now) =>
        RevokedAt is null && ReplacedBySessionId is null && now < ExpiresAt;

    public void Revoke(DateTimeOffset now)
    {
        RevokedAt ??= now;
    }

    /// <summary>
    /// Marks this session as rotated into <paramref name="replacementSessionId"/>. Rotating an
    /// already-rotated session is refused, because that is exactly the replay case the chain
    /// exists to detect.
    /// </summary>
    public void MarkReplacedBy(Guid replacementSessionId, DateTimeOffset now)
    {
        if (replacementSessionId == Guid.Empty)
        {
            throw new DomainException("A replacement session identifier is required.");
        }

        if (replacementSessionId == Id)
        {
            throw new DomainException("A session cannot replace itself.");
        }

        if (ReplacedBySessionId is not null)
        {
            throw new DomainException(
                "This session has already been rotated. Presenting its refresh token again " +
                "indicates replay and the rotation chain should be revoked.");
        }

        ReplacedBySessionId = replacementSessionId;
        RevokedAt ??= now;
    }
}
