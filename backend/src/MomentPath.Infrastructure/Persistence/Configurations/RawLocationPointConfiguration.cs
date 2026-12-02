using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MomentPath.Domain.Tracking;

namespace MomentPath.Infrastructure.Persistence.Configurations;

public sealed class RawLocationPointConfiguration : IEntityTypeConfiguration<RawLocationPoint>
{
    public void Configure(EntityTypeBuilder<RawLocationPoint> builder)
    {
        builder.ToTable("RawLocationPoints");

        builder.HasKey(p => p.Id);

        builder.Property(p => p.Id)
            .ValueGeneratedNever();

        builder.Property(p => p.ClientPointId)
            .HasMaxLength(Journey.ClientIdMaxLength)
            .IsRequired();

        builder.Property(p => p.RecordedAt).IsRequired();
        builder.Property(p => p.ReceivedAt).IsRequired();

        // Stored as SQL `float`, which holds an IEEE 754 double exactly.
        //
        // The approved data-access note (A-04) calls for decimal(9,6) coordinate columns, and
        // that still applies to the derived and public tiers, where coordinates are filtered and
        // compared. It is deliberately not applied here: this tier is declared append-only and
        // exact, and decimal(9,6) would silently round every fix on the way in. The rounding
        // would be below GPS accuracy and therefore invisible, which is exactly what makes it
        // the wrong default for the one table whose contents must never be altered.
        builder.Property(p => p.Latitude).IsRequired();
        builder.Property(p => p.Longitude).IsRequired();
        builder.Property(p => p.AccuracyMeters).IsRequired();

        builder.Property(p => p.ExclusionReason)
            .HasConversion<int?>();

        // Idempotency, as the approved location model requires: a retried batch cannot create a
        // second copy of a point, because the index refuses it.
        builder.HasIndex(p => new { p.UserId, p.ClientPointId })
            .IsUnique()
            .HasDatabaseName("UX_RawLocationPoints_UserId_ClientPointId");

        // Every read of this table is "one journey, in recorded order".
        builder.HasIndex(p => new { p.JourneyId, p.RecordedAt })
            .HasDatabaseName("IX_RawLocationPoints_JourneyId_RecordedAt");

        builder.HasOne(p => p.Journey)
            .WithMany()
            .HasForeignKey(p => p.JourneyId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired();

        // UserId is a plain indexed column with no foreign key, on purpose. A second cascade
        // path to Users — one through Journeys and one direct — is something SQL Server refuses
        // outright. Deleting a user still removes these rows, through the journey.
        builder.HasIndex(p => p.UserId)
            .HasDatabaseName("IX_RawLocationPoints_UserId");
    }
}
