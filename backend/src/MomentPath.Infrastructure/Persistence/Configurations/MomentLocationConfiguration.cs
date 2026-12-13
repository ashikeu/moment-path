using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MomentPath.Domain.Moments;
using MomentPath.Domain.Users;

namespace MomentPath.Infrastructure.Persistence.Configurations;

public sealed class MomentLocationConfiguration : IEntityTypeConfiguration<MomentLocation>
{
    public void Configure(EntityTypeBuilder<MomentLocation> builder)
    {
        builder.ToTable("MomentLocations");

        builder.HasKey(location => location.Id);

        builder.Property(location => location.Id)
            .ValueGeneratedNever();

        // Stored as SQL `float`, for the reason the raw location tier gives (D-35): this is a
        // recorded coordinate, not a derived one. It is also the centre of the 100 m circle that
        // decides what a free upload is worth, so it is kept exactly as it was recorded. A-04's
        // decimal(9,6) still stands for the public tier, which is the two columns below.
        builder.Property(location => location.Latitude).IsRequired();
        builder.Property(location => location.Longitude).IsRequired();

        // **The public tier, and the one place in this schema where the column type is a privacy
        // control rather than a storage decision.** A published point is approximate by
        // construction and rounded to three places before it is ever stored (A-02), so a column
        // that can hold more than three places can only hold a mistake. Narrowing it to exactly
        // that scale means an exact coordinate written here by some future mapping is rounded away
        // by SQL Server rather than published: the wrong code still runs, and still does not leak.
        //
        // decimal rather than the float the recorded coordinates above use, which is A-03's
        // division holding - exact where it was recorded, fixed-precision where it is derived. Six
        // digits of which three are decimals covers every longitude, -180.000 to 180.000.
        //
        // Nullable with no default, because a place that has never published has no public point
        // and must not be given one that reads as the equator.
        builder.Property(location => location.PublicLatitude)
            .HasColumnType("decimal(6,3)")
            .HasConversion<decimal?>();

        builder.Property(location => location.PublicLongitude)
            .HasColumnType("decimal(6,3)")
            .HasConversion<decimal?>();

        builder.Property(location => location.PublicLocationPublishedAt);

        builder.Property(location => location.GridCellKey)
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(location => location.FreeUploadsUsed).IsRequired();
        builder.Property(location => location.StoredMediaCount).IsRequired();
        builder.Property(location => location.CreatedAt).IsRequired();
        builder.Property(location => location.UpdatedAt).IsRequired();

        // The only query this table serves: "which of this user's anchors are in these nine
        // cells?" (D-49). Not unique, and deliberately so - one cell is about 111 m across, so it
        // may legitimately hold two anchors more than 100 m apart, and a unique index here would
        // merge two different places into one allowance. Membership is decided by distance, never
        // by the cell (see GeoGrid).
        builder.HasIndex(location => new { location.UserId, location.GridCellKey })
            .HasDatabaseName("IX_MomentLocations_UserId_GridCellKey");

        // No index on the public columns, and no geography column either. The first query that
        // reads them is Globe's bounding-box search, which is being built in this phase and does
        // not exist yet (A-04). An index chosen before the query it serves is a tuning decision
        // taken blind, which is the reasoning Phases 3 and 4 used to decline the same thing.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(location => location.UserId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired();
    }
}
