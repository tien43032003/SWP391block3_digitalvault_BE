using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using DigitalVaultEntity = global::DigitalVault.DAL.Entities.DigitalVault;
namespace DigitalVault.DAL.Context;
public partial class DigitalVaultDbContext
{
    partial void OnModelCreatingPartial(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RefreshToken>().Property(x => x.IsRevoked).IsConcurrencyToken();
        modelBuilder.Entity<HandoverRequest>().Property(x => x.Status).IsConcurrencyToken();
        modelBuilder.Entity<DigitalAsset>().Property(x => x.UpdatedAt).IsConcurrencyToken();
        modelBuilder.Entity<Authentication>().Property(x => x.UpdatedAt).IsConcurrencyToken();
        modelBuilder.Entity<User>().Property(x => x.UpdatedAt).IsConcurrencyToken();
        modelBuilder.Entity<DigitalVaultEntity>().Property(x => x.UpdatedAt).IsConcurrencyToken();
        modelBuilder.Entity<LegalVerification>().Property(x => x.Status).IsConcurrencyToken();
        modelBuilder.Entity<HandoverCase>().Property(x => x.Status).IsConcurrencyToken();
        modelBuilder.Entity<AssetDocument>().Property(x => x.Status).IsConcurrencyToken();
    }
}
