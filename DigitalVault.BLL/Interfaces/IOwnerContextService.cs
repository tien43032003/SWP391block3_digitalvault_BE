using DigitalVault.DAL.Entities;

namespace DigitalVault.BLL.Interfaces;

public interface IOwnerContextService
{
    Task<int> GetCurrentOwnerIdAsync(CancellationToken cancellationToken = default);
    Task<Vault> GetOwnedVaultAsync(int vaultId, int ownerId, bool requireActive = false, CancellationToken cancellationToken = default);
    Task<DigitalAsset> GetOwnedAssetAsync(int assetId, int ownerId, bool requireActiveVault = false, bool requireActiveAsset = false, CancellationToken cancellationToken = default);
    Task LogAuditAsync(int userId, string action, string entityType, int? entityId, string result = "Success", CancellationToken cancellationToken = default);
}
