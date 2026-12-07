using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Context;

// Bảng lưu nội dung tài liệu. Thêm bằng file partial riêng để không đụng vào file DbContext được scaffold
public partial class DigitalVaultDbContext
{
    public virtual DbSet<StoredDocument> StoredDocuments { get; set; }

    private static void ConfigureStoredDocuments(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StoredDocument>(entity =>
        {
            entity.ToTable("STORED_DOCUMENTS");
            entity.HasKey(e => e.DocumentId);
            entity.Property(e => e.DocumentId).HasMaxLength(32).IsUnicode(false).IsFixedLength();
            entity.Property(e => e.Content).IsRequired();
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
        });
    }
}
