using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MomentPath.Application.Authentication;
using MomentPath.Domain.Users;

namespace MomentPath.Infrastructure.Persistence;

public sealed class AuthenticationStore(MomentPathDbContext db) : IAuthenticationStore
{
    /// <summary>SQL Server error numbers for a unique index or unique constraint violation.</summary>
    private static readonly int[] UniqueViolationErrorNumbers = [2601, 2627];

    public async Task<(User User, ExternalIdentity Identity)?> FindByExternalIdentityAsync(
        ExternalIdentityProvider provider,
        string subject,
        CancellationToken cancellationToken)
    {
        var identity = await db.ExternalIdentities
            .Include(e => e.User)
            .FirstOrDefaultAsync(
                e => e.Provider == provider && e.Subject == subject,
                cancellationToken);

        if (identity?.User is null)
        {
            return null;
        }

        return (identity.User, identity);
    }

    /// <summary>
    /// Creates the account, or returns the one that already exists for this subject.
    /// </summary>
    /// <remarks>
    /// The duplicate check is the unique index on (Provider, Subject), not a prior read. Two
    /// devices signing in for the first time at the same moment would both pass a
    /// check-then-insert and create two accounts for one person; letting the insert fail and
    /// then re-reading is what actually prevents that.
    /// </remarks>
    public async Task<(User User, bool WasCreated)> LinkOrGetExistingAsync(
        User user,
        ExternalIdentity identity,
        CancellationToken cancellationToken)
    {
        db.Users.Add(user);
        db.ExternalIdentities.Add(identity);

        try
        {
            await db.SaveChangesAsync(cancellationToken);

            return (user, true);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            // Another request won the race. Detach our rejected entities so the context is clean,
            // then use the account that exists.
            db.Entry(user).State = EntityState.Detached;
            db.Entry(identity).State = EntityState.Detached;

            var existing = await FindByExternalIdentityAsync(
                identity.Provider,
                identity.Subject,
                cancellationToken);

            if (existing is { } found)
            {
                return (found.User, false);
            }

            // The constraint fired but no matching row is visible. Something other than the
            // subject collided, and silently inventing a result would be worse than failing.
            throw;
        }
    }

    public Task<UserSession?> FindSessionByRefreshTokenHashAsync(
        byte[] refreshTokenHash,
        CancellationToken cancellationToken)
    {
        return db.UserSessions
            .FirstOrDefaultAsync(s => s.RefreshTokenHash == refreshTokenHash, cancellationToken);
    }

    public async Task AddSessionAsync(UserSession session, CancellationToken cancellationToken)
    {
        await db.UserSessions.AddAsync(session, cancellationToken);
    }

    public Task<User?> FindUserByIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        return db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
    }

    public async Task<int> RevokeAllSessionsForUserAsync(
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var sessions = await db.UserSessions
            .Where(s => s.UserId == userId && s.RevokedAt == null)
            .ToListAsync(cancellationToken);

        foreach (var session in sessions)
        {
            session.Revoke(now);
        }

        return sessions.Count;
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        return db.SaveChangesAsync(cancellationToken);
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException sqlException &&
        UniqueViolationErrorNumbers.Contains(sqlException.Number);
}
