using Microsoft.EntityFrameworkCore;
using MomentPath.Domain.Users;

namespace MomentPath.Infrastructure.Persistence;

/// <summary>
/// The Moment Path application database context.
/// <para>
/// Phase 1 establishes only the identity and session tables. Location, Moment, media, privacy
/// and relationship tables are added by their own approved phases, so that the schema grows
/// with verified requirements instead of being guessed in advance.
/// </para>
/// </summary>
public sealed class MomentPathDbContext(DbContextOptions<MomentPathDbContext> options)
    : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<ExternalIdentity> ExternalIdentities => Set<ExternalIdentity>();

    public DbSet<UserSession> UserSessions => Set<UserSession>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MomentPathDbContext).Assembly);
    }
}
