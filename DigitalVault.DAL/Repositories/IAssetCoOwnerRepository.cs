using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface IAssetCoOwnerRepository
{
    Task<IReadOnlyList<AssetCoOwner>> GetByAssetIdAsync(int assetId, string? status, CancellationToken cancellationToken = default);
    Task<AssetCoOwner?> GetByIdWithAssetAndVaultAsync(int coOwnerId, CancellationToken cancellationToken = default);
    Task<bool> HasActiveCoOwnerAsync(int assetId, int userId, CancellationToken cancellationToken = default);
    Task AddAsync(AssetCoOwner coOwner, CancellationToken cancellationToken = default);
    Task UpdateAsync(AssetCoOwner coOwner, CancellationToken cancellationToken = default);
}
