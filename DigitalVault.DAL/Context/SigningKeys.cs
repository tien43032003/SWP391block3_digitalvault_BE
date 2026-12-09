using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DigitalVault.DAL.Context;

public class SigningKeyConfiguration : IEntityTypeConfiguration<UserSigningKey>
{
    public void Configure(EntityTypeBuilder<UserSigningKey> builder)
    {
        builder.ToTable("USER_SIGNING_KEYS");

        builder.HasKey(e => e.KeyId);
        
        builder.Property(e => e.KeyId)
            .HasColumnName("KEY_ID")
            .ValueGeneratedOnAdd();

        builder.Property(e => e.UserId)
            .HasColumnName("USER_ID")
            .IsRequired();

        builder.Property(e => e.PublicKeyPem)
            .HasColumnName("PUBLIC_KEY_PEM")
            .IsRequired()
            .HasMaxLength(int.MaxValue);

        builder.Property(e => e.Status)
            .HasColumnName("STATUS")
            .IsRequired()
            .HasMaxLength(20)
            .HasDefaultValue("Active");

        builder.Property(e => e.CreatedAt)
            .HasColumnName("CREATED_AT")
            .IsRequired()
            .HasDefaultValueSql("GETUTCDATE()");

        builder.Property(e => e.RevokedAt)
            .HasColumnName("REVOKED_AT");

        // Foreign key relationship
        builder.HasOne(e => e.User)
            .WithMany()
            .HasForeignKey(e => e.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // Indexes
        builder.HasIndex(e => e.UserId)
            .HasDatabaseName("IX_USER_SIGNING_KEYS_USER_ID");

        builder.HasIndex(e => e.Status)
            .HasDatabaseName("IX_USER_SIGNING_KEYS_STATUS");

        // Unique constraint: only one active key per user
        builder.HasIndex(e => new { e.UserId, e.Status })
            .HasDatabaseName("IX_USER_SIGNING_KEYS_USER_STATUS")
            .IsUnique()
            .HasFilter("[STATUS] = 'Active'");
    }
}