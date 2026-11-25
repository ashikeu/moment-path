using MomentPath.Domain.Common;

namespace MomentPath.Domain.Users;

/// <summary>
/// The lifecycle state of an account. Deletion is represented as a state rather than an
/// immediate row removal so that the account-lifecycle work approved for a later phase can
/// process deletion properly instead of destroying referenced data mid-request.
/// </summary>
public enum UserStatus
{
    Active = 1,
    Suspended = 2,
    PendingDeletion = 3,
}

/// <summary>
/// A Moment Path account.
/// <para>
/// This entity never holds a password or any credential. Google Sign-In is the only approved
/// authentication method, so identity is established exclusively through a linked
/// <see cref="ExternalIdentity"/>. Email is stored only as profile information: it is never
/// the identity key, because a Google account's email address can change while its subject
/// identifier cannot.
/// </para>
/// </summary>
public sealed class User
{
    public const int DisplayNameMaxLength = 80;
    public const int EmailMaxLength = 320;
    public const int AvatarUrlMaxLength = 2048;

    // Required by EF Core materialisation.
    private User()
    {
    }

    private User(
        Guid id,
        string displayName,
        string? email,
        string? avatarUrl,
        DateTimeOffset createdAt)
    {
        Id = id;
        DisplayName = displayName;
        Email = email;
        AvatarUrl = avatarUrl;
        Status = UserStatus.Active;
        CreatedAt = createdAt;
        LastSeenAt = createdAt;
    }

    public Guid Id { get; private set; }

    public string DisplayName { get; private set; } = string.Empty;

    /// <summary>Profile information only. Never used to look up or match an identity.</summary>
    public string? Email { get; private set; }

    public string? AvatarUrl { get; private set; }

    public UserStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    public static User Create(
        string displayName,
        string? email,
        string? avatarUrl,
        DateTimeOffset now)
    {
        var trimmedName = (displayName ?? string.Empty).Trim();

        if (trimmedName.Length == 0)
        {
            throw new DomainException("A user must have a display name.");
        }

        if (trimmedName.Length > DisplayNameMaxLength)
        {
            trimmedName = trimmedName[..DisplayNameMaxLength];
        }

        var normalisedEmail = string.IsNullOrWhiteSpace(email) ? null : email.Trim();

        if (normalisedEmail is { Length: > EmailMaxLength })
        {
            throw new DomainException("Email exceeds the maximum supported length.");
        }

        var normalisedAvatar = string.IsNullOrWhiteSpace(avatarUrl) ? null : avatarUrl.Trim();

        if (normalisedAvatar is { Length: > AvatarUrlMaxLength })
        {
            // An over-long avatar URL is not worth failing a sign-in over; drop it instead.
            normalisedAvatar = null;
        }

        return new User(Guid.CreateVersion7(), trimmedName, normalisedEmail, normalisedAvatar, now);
    }

    /// <summary>
    /// Refreshes the profile fields that the identity provider owns. Called on sign-in so that
    /// a changed Google display name or avatar is reflected without touching identity.
    /// </summary>
    public void UpdateProfileFromProvider(string displayName, string? email, string? avatarUrl)
    {
        var trimmedName = (displayName ?? string.Empty).Trim();

        if (trimmedName.Length > 0)
        {
            DisplayName = trimmedName.Length > DisplayNameMaxLength
                ? trimmedName[..DisplayNameMaxLength]
                : trimmedName;
        }

        if (!string.IsNullOrWhiteSpace(email) && email.Trim().Length <= EmailMaxLength)
        {
            Email = email.Trim();
        }

        if (!string.IsNullOrWhiteSpace(avatarUrl) && avatarUrl.Trim().Length <= AvatarUrlMaxLength)
        {
            AvatarUrl = avatarUrl.Trim();
        }
    }

    public void RecordSeen(DateTimeOffset now)
    {
        if (now > LastSeenAt)
        {
            LastSeenAt = now;
        }
    }

    public bool CanAuthenticate => Status == UserStatus.Active;
}
