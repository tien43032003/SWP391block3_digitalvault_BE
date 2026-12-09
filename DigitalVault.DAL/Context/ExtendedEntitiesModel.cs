using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Context;

public partial class DigitalVaultDbContext
{
    public virtual DbSet<AssetType> AssetTypes => Set<AssetType>();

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
}
