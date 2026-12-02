using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MomentPath.Domain.Tracking;
using MomentPath.Domain.Users;

namespace MomentPath.Infrastructure.Persistence.Configurations;

public sealed class JourneyConfiguration : IEntityTypeConfiguration<Journey>
{
    public void Configure(EntityTypeBuilder<Journey> builder)
    {
        builder.ToTable("Journeys");

        builder.HasKey(j => j.Id);

        builder.Property(j => j.Id)
            .ValueGeneratedNever();

        builder.Property(j => j.ClientJourneyId)
            .HasMaxLength(Journey.ClientIdMaxLength)
            .IsRequired();

        builder.Property(j => j.ProfileName)
            .HasMaxLength(Journey.ProfileNameMaxLength)
            .IsRequired();

        builder.Property(j => j.State)
            .HasConversion<int>()
            .IsRequired();

        builder.Property(j => j.StartedAt).IsRequired();
        builder.Property(j => j.CreatedAt).IsRequired();
        builder.Property(j => j.UpdatedAt).IsRequired();

        // The device identifier is what every operation addresses, and it is what makes the
        // whole synchronisation path idempotent. Uniqueness per user is therefore enforced by
        // the database rather than by a prior read, which two concurrent sync runs would race.
        builder.HasIndex(j => new { j.UserId, j.ClientJourneyId })
            .IsUnique()
            .HasDatabaseName("UX_Journeys_UserId_ClientJourneyId");

        // Journey history is always "this user's, newest first".
        builder.HasIndex(j => new { j.UserId, j.StartedAt })
            .IsDescending(false, true)
            .HasDatabaseName("IX_Journeys_UserId_StartedAt");

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(j => j.UserId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired();
    }
}
