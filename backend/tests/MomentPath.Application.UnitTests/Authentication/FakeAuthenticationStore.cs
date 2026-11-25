using MomentPath.Application.Authentication;
using MomentPath.Domain.Users;

namespace MomentPath.Application.UnitTests.Authentication;

/// <summary>
/// An in-memory <see cref="IAuthenticationStore"/>.
/// </summary>
/// <remarks>
/// Models the one behaviour that actually matters for these tests: the unique constraint on
/// (provider, subject). <see cref="LinkOrGetExistingAsync"/> therefore returns the existing
/// account instead of creating a second one, exactly as the real store does when SQL Server
/// rejects the insert.
/// </remarks>
public sealed class FakeAuthenticationStore : IAuthenticationStore
{
    private readonly List<User> _users = [];
    private readonly List<ExternalIdentity> _identities = [];
    private readonly List<UserSession> _sessions = [];

    public int SaveChangesCallCount { get; private set; }

    public IReadOnlyList<User> Users => _users;

    public IReadOnlyList<UserSession> Sessions => _sessions;

    /// <summary>Simulates another request winning the create race.</summary>
    public Func<(User User, ExternalIdentity Identity)>? ConcurrentWinner { get; set; }

    public void Seed(User user, ExternalIdentity identity)
    {
        _users.Add(user);
        _identities.Add(identity);
    }

    public Task<(User User, ExternalIdentity Identity)?> FindByExternalIdentityAsync(
        ExternalIdentityProvider provider,
        string subject,
        CancellationToken cancellationToken)
    {
        var identity = _identities.FirstOrDefault(
            i => i.Provider == provider && i.Subject == subject);

        if (identity is null)
        {
            return Task.FromResult<(User, ExternalIdentity)?>(null);
        }

        var user = _users.First(u => u.Id == identity.UserId);

        return Task.FromResult<(User, ExternalIdentity)?>((user, identity));
    }

    public Task<(User User, bool WasCreated)> LinkOrGetExistingAsync(
        User user,
        ExternalIdentity identity,
        CancellationToken cancellationToken)
    {
        if (ConcurrentWinner is not null)
        {
            var winner = ConcurrentWinner();

            if (!_users.Contains(winner.User))
            {
                Seed(winner.User, winner.Identity);
            }

            return Task.FromResult((winner.User, false));
        }

        var clash = _identities.FirstOrDefault(
            i => i.Provider == identity.Provider && i.Subject == identity.Subject);

        if (clash is not null)
        {
            return Task.FromResult((_users.First(u => u.Id == clash.UserId), false));
        }

        Seed(user, identity);

        return Task.FromResult((user, true));
    }

    public Task<UserSession?> FindSessionByRefreshTokenHashAsync(
        byte[] refreshTokenHash,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(
            _sessions.FirstOrDefault(s => s.RefreshTokenHash.SequenceEqual(refreshTokenHash)));
    }

    public Task AddSessionAsync(UserSession session, CancellationToken cancellationToken)
    {
        _sessions.Add(session);
        return Task.CompletedTask;
    }

    public Task<User?> FindUserByIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        return Task.FromResult(_users.FirstOrDefault(u => u.Id == userId));
    }

    public Task<int> RevokeAllSessionsForUserAsync(
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var affected = _sessions.Where(s => s.UserId == userId && s.RevokedAt is null).ToList();

        foreach (var session in affected)
        {
            session.Revoke(now);
        }

        return Task.FromResult(affected.Count);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        SaveChangesCallCount++;
        return Task.CompletedTask;
    }
}

/// <summary>A verifier whose outcome the test chooses.</summary>
public sealed class FakeGoogleIdTokenVerifier : IGoogleIdTokenVerifier
{
    public VerifiedGoogleIdentity? Identity { get; set; }

    public GoogleTokenRejection? RejectWith { get; set; }

    public string? LastTokenSeen { get; private set; }

    public Task<VerifiedGoogleIdentity> VerifyAsync(
        string idToken,
        CancellationToken cancellationToken)
    {
        LastTokenSeen = idToken;

        if (RejectWith is { } reason)
        {
            throw new GoogleTokenVerificationException(reason, $"Rejected: {reason}.");
        }

        return Task.FromResult(
            Identity ?? throw new InvalidOperationException("Set Identity or RejectWith."));
    }
}
