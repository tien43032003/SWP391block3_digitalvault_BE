using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface IDigitalAssetRepository
{
    Task<IReadOnlyList<DigitalAsset>> GetByVaultIdAsync(int vaultId, string? status, CancellationToken cancellationToken = default);
    Task<DigitalAsset?> GetByIdWithVaultAsync(int assetId, CancellationToken cancellationToken = default);
    Task<DigitalAsset?> GetByIdWithDetailsAsync(int assetId, CancellationToken cancellationToken = default);
    Task AddAsync(DigitalAsset asset, CancellationToken cancellationToken = default);
    Task UpdateAsync(DigitalAsset asset, CancellationToken cancellationToken = default);
    Task RevokeWithChildrenAsync(DigitalAsset asset, DateTime utcNow, CancellationToken cancellationToken = default);
}
