using Microsoft.EntityFrameworkCore;
using MomentPath.Domain.Tracking;
using MomentPath.Domain.Users;

namespace MomentPath.Infrastructure.Persistence;

/// <summary>
/// The Moment Path application database context.
/// <para>
/// Phase 1 established the identity and session tables; Phase 3 adds the journey, raw location
/// and tracking-gap tables. Moment, media, privacy and relationship tables are added by their
/// own approved phases, so that the schema grows with verified requirements instead of being
/// guessed in advance.
/// </para>
/// </summary>
public sealed class MomentPathDbContext(DbContextOptions<MomentPathDbContext> options)
    : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<ExternalIdentity> ExternalIdentities => Set<ExternalIdentity>();

    public DbSet<UserSession> UserSessions => Set<UserSession>();

    public DbSet<Journey> Journeys => Set<Journey>();

    /// <summary>
    /// The append-only bottom tier of the location model. Nothing in the application updates or
    /// deletes a row here; derived geometry is built from it and never replaces it.
    /// </summary>
    public DbSet<RawLocationPoint> RawLocationPoints => Set<RawLocationPoint>();

    /// <summary>
    /// Tracking gaps as first-class rows, so that a gap can be drawn as a gap rather than
    /// inferred from points that have simply not synchronised yet.
    /// </summary>
    public DbSet<TrackingGap> TrackingGaps => Set<TrackingGap>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MomentPathDbContext).Assembly);
    }
}
