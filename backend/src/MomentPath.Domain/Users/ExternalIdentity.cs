using MomentPath.Domain.Common;

namespace MomentPath.Domain.Users;

public enum ExternalIdentityProvider
{
    Google = 1,
}

/// <summary>
/// Links a Moment Path <see cref="User"/> to an identity at an external provider.
/// <para>
/// For Google this stores the <c>sub</c> claim, which is the stable subject identifier. Email
/// is deliberately not stored here and is never used for matching, because Google documents
/// <c>sub</c> as the only claim guaranteed stable for a given account.
/// </para>
/// </summary>
public sealed class ExternalIdentity
{
    public const int SubjectMaxLength = 255;

    private ExternalIdentity()
    {
    }

    private ExternalIdentity(
        Guid id,
        Guid userId,
        ExternalIdentityProvider provider,
        string subject,
        DateTimeOffset now)
    {
        Id = id;
        UserId = userId;
        Provider = provider;
        Subject = subject;
        CreatedAt = now;
        LastAuthenticatedAt = now;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public ExternalIdentityProvider Provider { get; private set; }

    /// <summary>The provider's stable subject identifier. Unique per provider.</summary>
    public string Subject { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset LastAuthenticatedAt { get; private set; }

    public User? User { get; private set; }

    public static ExternalIdentity Create(
        Guid userId,
        ExternalIdentityProvider provider,
        string subject,
        DateTimeOffset now)
    {
        if (userId == Guid.Empty)
        {
            throw new DomainException("An external identity must belong to a user.");
        }

        var trimmedSubject = (subject ?? string.Empty).Trim();

        if (trimmedSubject.Length == 0)
        {
            throw new DomainException("An external identity must have a provider subject.");
        }

        if (trimmedSubject.Length > SubjectMaxLength)
        {
            throw new DomainException("Provider subject exceeds the maximum supported length.");
        }

        return new ExternalIdentity(Guid.CreateVersion7(), userId, provider, trimmedSubject, now);
    }

    public void RecordAuthentication(DateTimeOffset now)
    {
        if (now > LastAuthenticatedAt)
        {
            LastAuthenticatedAt = now;
        }
    }
}
