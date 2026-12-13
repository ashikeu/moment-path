using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MomentPath.Domain.Common;
using MomentPath.Domain.Moments;

namespace MomentPath.Infrastructure.Persistence.Configurations;

public sealed class MomentConfiguration : IEntityTypeConfiguration<Moment>
{
    public void Configure(EntityTypeBuilder<Moment> builder)
    {
        builder.ToTable("Moments");

        builder.HasKey(moment => moment.Id);

        builder.Property(moment => moment.Id)
            .ValueGeneratedNever();

        builder.Property(moment => moment.ClientMomentId)
            .HasMaxLength(ClientIdentifier.MaxLength)
            .IsRequired();

        builder.Property(moment => moment.CapturedAt).IsRequired();
        builder.Property(moment => moment.ReceivedAt).IsRequired();

        // SQL `float`, as the raw tier does and for the same reason (D-35): these are the
        // coordinates of a capture that happened, kept as they were recorded. They are also
        // exact, owner-only data that no public contract may reach (A-01) - a public surface gets
        // a separate, degraded, stored coordinate when Globe exists (A-02, D-58).
        builder.Property(moment => moment.Latitude).IsRequired();
        builder.Property(moment => moment.Longitude).IsRequired();
        builder.Property(moment => moment.AccuracyMeters).IsRequired();
        builder.Property(moment => moment.IsMocked).IsRequired();

        builder.Property(moment => moment.Visibility)
            .HasConversion<int>()
            .IsRequired();

        // nvarchar(max), on purpose, and this is the one column where the obvious choice is
        // wrong. The promised limit is 2,000 **grapheme clusters** (D-51), and a grapheme can be
        // many UTF-16 code units: 2,000 family emoji are over 40,000 of them. Any nvarchar(n)
        // here would be a second, invisible limit that refuses text the stated rule allows -
        // which is precisely the failure D-51 exists to prevent, one layer further down. SQL
        // Server still stores ordinary text inline and only pays for off-page storage when the
        // text is pathological.
        builder.Property(moment => moment.Text);

        builder.Property(moment => moment.TextGraphemeLength).IsRequired();
        builder.Property(moment => moment.CreatedAt).IsRequired();
        builder.Property(moment => moment.UpdatedAt).IsRequired();

        // The device identifier, which every operation addresses and which makes the upload path
        // idempotent (M-08). Unique per user in the database rather than by a prior read, because
        // two sync runs can retry one capture at once and check-then-insert races.
        builder.HasIndex(moment => new { moment.UserId, moment.ClientMomentId })
            .IsUnique()
            .HasDatabaseName("UX_Moments_UserId_ClientMomentId");

        // D-49's duplicate rule, enforced by the database and not only by the service's prior
        // read: two Moments at one anchor with the same capture instant are one capture sent
        // twice. The service checks first so the user gets a clear refusal; this index is what
        // holds when two requests check at the same moment. It also serves that check's query.
        builder.HasIndex(moment => new { moment.LocationId, moment.CapturedAt })
            .IsUnique()
            .HasDatabaseName("UX_Moments_LocationId_CapturedAt");

        // Every list of Moments is "this user's, newest capture first".
        builder.HasIndex(moment => new { moment.UserId, moment.CapturedAt })
            .IsDescending(false, true)
            .HasDatabaseName("IX_Moments_UserId_CapturedAt");

        // Globe reads public Moments by place. Without this, finding them means scanning every
        // Moment in the table and testing its visibility; with it, the public ones are a seek and
        // the join to their places follows. Filtered to Public for the same reason the index above
        // is filtered: the overwhelming majority of rows are private and have no business enlarging
        // an index that only the public surface reads.
        builder.HasIndex(moment => new { moment.Visibility, moment.CapturedAt })
            .IsDescending(false, true)
            .HasDatabaseName("IX_Moments_Visibility_CapturedAt")
            .HasFilter($"[Visibility] = {(int)MomentVisibility.Public}");

        builder.HasOne(moment => moment.Location)
            .WithMany()
            .HasForeignKey(moment => moment.LocationId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired();

        // UserId is a plain column with no foreign key, the same decision the raw location tier
        // made: a second cascade path to Users - one through MomentLocations and one direct - is
        // something SQL Server refuses outright. Deleting a user still removes these rows, through
        // the anchor. It is covered by the two indexes above rather than by one of its own.
    }
}
