using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MomentPath.Domain.Users;

namespace MomentPath.Infrastructure.Persistence.Configurations;

public sealed class UserSessionConfiguration : IEntityTypeConfiguration<UserSession>
{
    public void Configure(EntityTypeBuilder<UserSession> builder)
    {
        builder.ToTable("UserSessions");

        builder.HasKey(s => s.Id);

        builder.Property(s => s.Id)
            .ValueGeneratedNever();

        // Fixed-length binary: a SHA-256 hash is always exactly 32 bytes, and binary(32)
        // compares faster and indexes smaller than a hex or base64 string.
        builder.Property(s => s.RefreshTokenHash)
            .HasColumnType("binary(32)")
            .IsRequired();

        builder.Property(s => s.DeviceLabel)
            .HasMaxLength(UserSession.DeviceLabelMaxLength);

        builder.Property(s => s.CreatedAt)
            .IsRequired();

        builder.Property(s => s.ExpiresAt)
            .IsRequired();

        // Refresh lookup is by hash, so it must be unique and indexed. Uniqueness also means a
        // hash collision or a duplicated insert fails loudly rather than silently creating two
        // sessions that answer to the same token.
        builder.HasIndex(s => s.RefreshTokenHash)
            .IsUnique()
            .HasDatabaseName("UX_UserSessions_RefreshTokenHash");

        // Supports listing and bulk-revoking a user's sessions.
        builder.HasIndex(s => new { s.UserId, s.ExpiresAt })
            .HasDatabaseName("IX_UserSessions_UserId_ExpiresAt");

        builder.HasOne(s => s.User)
            .WithMany()
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired();
    }
}
