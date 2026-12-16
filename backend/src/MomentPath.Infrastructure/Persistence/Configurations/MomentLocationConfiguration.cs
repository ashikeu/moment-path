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

        // **Not nullable, and defaulted false** (D-84, option B). A three-state column - marked,
        // not marked, nobody said - would have exactly one honest reading for the third state, and
        // it is the second one: a place whose owner has never touched this control is a place that
        // may publish. Writing that as `false` says so once, in the schema, rather than leaving
        // every reader to decide what a null means about somebody's privacy.
        //
        // The default is what makes this migration additive over the Moments already stored: a
        // place recorded before this column existed is not marked, which is what it was.
        builder.Property(location => location.IsNeverPublic)
            .IsRequired()
            .HasDefaultValue(false);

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

        // **Added once the query existed, and shaped by it** (A-04). Globe filters on latitude
        // first and then longitude, so that is the key order; a place that has never published is
        // excluded by the filter, which keeps the index to the rows Globe can actually return
        // rather than every anchor the product has ever recorded.
        //
        // Still no `geography` column and no spatial index. A rectangle on two decimal columns is
        // a range seek, which this serves; geography earns its place when the query stops being a
        // rectangle - a radius, or a true distance ordering - and not before. Three phases have now
        // declined to add one, each time because nothing asked for it.
        builder.HasIndex(location => new { location.PublicLatitude, location.PublicLongitude })
            .HasDatabaseName("IX_MomentLocations_PublicLatitude_PublicLongitude")
            .HasFilter("[PublicLatitude] IS NOT NULL");
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(location => location.UserId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired();
    }
}
