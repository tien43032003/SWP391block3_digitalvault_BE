using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Context;

public partial class DigitalVaultDbContext
{
    public virtual DbSet<UserSigningKey> UserSigningKeys => Set<UserSigningKey>();

    private static void ConfigureSigningKeys(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UserSigningKey>(entity =>
        {
            entity.ToTable("USER_SIGNING_KEYS");
            entity.HasKey(e => e.KeyId);

            entity.HasIndex(e => e.UserId)
                .HasDatabaseName("IX_USER_SIGNING_KEYS_UserId");

            entity.HasIndex(e => e.UserId)
                .IsUnique()
                .HasDatabaseName("UX_USER_SIGNING_KEYS_Active")
                .HasFilter("\"Status\" = 'Active'");

            entity.Property(e => e.PublicKeyPem)
                .IsRequired();

            entity.Property(e => e.Status)
                .IsRequired()
                .HasMaxLength(20)
                .IsUnicode(false)
                .HasDefaultValue("Active")
                .IsConcurrencyToken();

            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP");

            entity.HasOne(d => d.User)
                .WithMany()
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_UserSigningKeys_Users");
        });
    }
}
