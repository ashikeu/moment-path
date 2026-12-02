using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MomentPath.Domain.Tracking;

namespace MomentPath.Infrastructure.Persistence.Configurations;

public sealed class TrackingGapConfiguration : IEntityTypeConfiguration<TrackingGap>
{
    public void Configure(EntityTypeBuilder<TrackingGap> builder)
    {
        builder.ToTable("TrackingGaps");

        builder.HasKey(g => g.Id);

        builder.Property(g => g.Id)
            .ValueGeneratedNever();

        builder.Property(g => g.ClientGapId)
            .HasMaxLength(Journey.ClientIdMaxLength)
            .IsRequired();

        builder.Property(g => g.StartedAt).IsRequired();
        builder.Property(g => g.ReceivedAt).IsRequired();

        builder.Property(g => g.Reason)
            .HasConversion<int>()
            .IsRequired();

        // A gap is reported twice in the normal case: once when it opens and again when it
        // closes. Uniqueness per user is what makes the second report an update of the first
        // instead of a second gap covering the same minutes.
        builder.HasIndex(g => new { g.UserId, g.ClientGapId })
            .IsUnique()
            .HasDatabaseName("UX_TrackingGaps_UserId_ClientGapId");

        builder.HasIndex(g => new { g.JourneyId, g.StartedAt })
            .HasDatabaseName("IX_TrackingGaps_JourneyId_StartedAt");

        builder.HasOne(g => g.Journey)
            .WithMany()
            .HasForeignKey(g => g.JourneyId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired();

        // No foreign key on UserId, for the same reason as RawLocationPoints: two cascade paths
        // to Users is not something SQL Server allows.
        builder.HasIndex(g => g.UserId)
            .HasDatabaseName("IX_TrackingGaps_UserId");
    }
}
