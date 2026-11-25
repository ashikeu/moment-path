using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MomentPath.Domain.Users;

namespace MomentPath.Infrastructure.Persistence.Configurations;

public sealed class ExternalIdentityConfiguration : IEntityTypeConfiguration<ExternalIdentity>
{
    public void Configure(EntityTypeBuilder<ExternalIdentity> builder)
    {
        builder.ToTable("ExternalIdentities");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Id)
            .ValueGeneratedNever();

        builder.Property(e => e.Provider)
            .HasConversion<int>()
            .IsRequired();

        builder.Property(e => e.Subject)
            .HasMaxLength(ExternalIdentity.SubjectMaxLength)
            .IsRequired();

        builder.Property(e => e.CreatedAt)
            .IsRequired();

        builder.Property(e => e.LastAuthenticatedAt)
            .IsRequired();

        // The database, not application code, is what actually prevents duplicate accounts for
        // the same Google subject under concurrent first-time sign-ins.
        builder.HasIndex(e => new { e.Provider, e.Subject })
            .IsUnique()
            .HasDatabaseName("UX_ExternalIdentities_Provider_Subject");

        builder.HasOne(e => e.User)
            .WithMany()
            .HasForeignKey(e => e.UserId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired();
    }
}
