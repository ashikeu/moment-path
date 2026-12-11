using Microsoft.EntityFrameworkCore;
using MomentPath.Domain.Moments;
using MomentPath.Domain.Tracking;
using MomentPath.Domain.Users;

namespace MomentPath.Infrastructure.Persistence;

/// <summary>
/// The Moment Path application database context.
/// <para>
/// Phase 1 established the identity and session tables; Phase 3 added the journey, raw location
/// and tracking-gap tables; Phase 5 adds the Moment, location-anchor and media-asset tables.
/// Privacy projections and relationship tables are added by their own approved phases, so that
/// the schema grows with verified requirements instead of being guessed in advance.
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

    /// <summary>
    /// The places a user has captured at, and the allowance each one holds.
    /// </summary>
    /// <remarks>
    /// The long-lived half of the Moment model: an anchor outlives every Moment at it, because
    /// the free tier is spent once per place and never refills (D-49).
    /// </remarks>
    public DbSet<MomentLocation> MomentLocations => Set<MomentLocation>();

    /// <summary>One occasion at a place: text, one file, or both (D-58).</summary>
    public DbSet<Moment> Moments => Set<Moment>();

    /// <summary>
    /// Where a Moment's photo or video is. The bytes themselves are never in SQL Server.
    /// </summary>
    public DbSet<MomentAsset> MomentAssets => Set<MomentAsset>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MomentPathDbContext).Assembly);
    }
}
