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
        // decimal(9,6) still stands for the public tier, which does not exist yet.
        builder.Property(location => location.Latitude).IsRequired();
        builder.Property(location => location.Longitude).IsRequired();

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

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(location => location.UserId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired();
    }
}
