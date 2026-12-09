using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Context;

public partial class DigitalVaultDbContext
{
    public virtual DbSet<AssetType> AssetTypes => Set<AssetType>();
    public virtual DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();

    private static void ConfigureAssetTypes(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AssetType>(entity =>
        {
            entity.ToTable("ASSET_TYPES");
            entity.HasKey(e => e.TypeId);
            entity.Property(e => e.Code)
                .IsRequired()
                .HasMaxLength(50)
                .IsUnicode(false);
            entity.HasIndex(e => e.Code).IsUnique();
            entity.Property(e => e.Name)
                .IsRequired()
                .HasMaxLength(100);
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true);
            entity.Property(e => e.SortOrder)
                .HasDefaultValue(0);
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP");
        });
    }

    private static void ConfigureSystemSettings(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SystemSetting>(entity =>
        {
            entity.ToTable("SYSTEM_SETTINGS");
            entity.HasKey(e => e.SettingKey);
            entity.Property(e => e.SettingKey)
                .HasMaxLength(100);
            entity.Property(e => e.Value)
                .IsRequired()
                .HasMaxLength(500);
            entity.Property(e => e.Description)
                .IsRequired()
                .HasMaxLength(255);
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP");

            entity.HasOne(d => d.UpdatedByNavigation)
                .WithMany()
                .HasForeignKey(d => d.UpdatedBy)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK_SystemSettings_Users");
        });
    }
}
