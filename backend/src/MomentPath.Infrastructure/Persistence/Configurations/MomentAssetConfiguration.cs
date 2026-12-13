using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MomentPath.Domain.Moments;

namespace MomentPath.Infrastructure.Persistence.Configurations;

public sealed class MomentAssetConfiguration : IEntityTypeConfiguration<MomentAsset>
{
    public void Configure(EntityTypeBuilder<MomentAsset> builder)
    {
        builder.ToTable("MomentAssets");

        builder.HasKey(asset => asset.Id);

        builder.Property(asset => asset.Id)
            .ValueGeneratedNever();

        builder.Property(asset => asset.Kind)
            .HasConversion<int>()
            .IsRequired();

        builder.Property(asset => asset.StorageKey)
            .HasMaxLength(MomentAsset.StorageKeyMaxLength)
            .IsRequired();

        builder.Property(asset => asset.ByteSize).IsRequired();

        // Null for a photo. An integer count of milliseconds rather than a time column, because
        // the value comes out of an MP4 container as a timescale and a count (D-60) and an
        // integer cannot drift the way a floating-point second count can.
        builder.Property(asset => asset.DurationMilliseconds);

        builder.Property(asset => asset.UploadTier)
            .HasConversion<int>()
            .IsRequired();

        // Stored as the EXIF number it came from (1-8), with a default of 1 so that the rows
        // written before M-06 existed read as "no rotation" rather than as zero, which is not an
        // orientation at all. Every one of those rows is a photograph that still has its EXIF in
        // it, which is what the backfill in this migration's notes is for.
        builder.Property(asset => asset.Orientation)
            .HasConversion<int>()
            .HasDefaultValue(MediaOrientation.Normal)
            .IsRequired();

        // Nullable on purpose, and the null is the whole point: it marks a file written before
        // stripping existed, which is the set the one-off pass has to find (I-37). A default would
        // make every such row claim it had been cleaned.
        builder.Property(asset => asset.MetadataStrippedAt);

        // Indexed because the pass's only query is "which rows are still null?", and without this
        // that query is a scan of every asset in the product every time it runs. Filtered, so the
        // index holds only the rows that are still outstanding and empties itself as the pass
        // works through them.
        builder.HasIndex(asset => asset.MetadataStrippedAt)
            .HasDatabaseName("IX_MomentAssets_MetadataStrippedAt")
            .HasFilter("[MetadataStrippedAt] IS NULL");

        builder.Property(asset => asset.StoredAt).IsRequired();
        builder.Property(asset => asset.UpdatedAt).IsRequired();

        // ContentType is not a column. It is derived from Kind, so a row cannot claim a content
        // type its kind contradicts, and nothing a client sent can be served back as a header.
        builder.Ignore(asset => asset.ContentType);
        builder.Ignore(asset => asset.Duration);

        // One asset per Moment (D-58), enforced here and not only by the navigation being
        // singular. A replacement mutates this row rather than inserting a second one, so the
        // constraint holds at every instant rather than only between statements.
        builder.HasIndex(asset => asset.MomentId)
            .IsUnique()
            .HasDatabaseName("UX_MomentAssets_MomentId");

        // Deleting a Moment deletes its asset row. The bytes on disk are a separate act, after
        // the commit, by the service (D-63) - a cascade cannot delete a file, and pretending
        // otherwise is how orphaned media accumulates.
        builder.HasOne(asset => asset.Moment)
            .WithOne(moment => moment.Media)
            .HasForeignKey<MomentAsset>(asset => asset.MomentId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired();
    }
}
