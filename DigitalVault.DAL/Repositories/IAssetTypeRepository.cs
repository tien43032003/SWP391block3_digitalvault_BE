using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface IAssetTypeRepository
{
    Task<IReadOnlyList<AssetType>> GetAllAsync(bool? isActive, CancellationToken cancellationToken = default);
    Task<AssetType?> GetByIdAsync(int assetTypeId, CancellationToken cancellationToken = default);
    Task<AssetType?> GetByCodeAsync(string typeCode, CancellationToken cancellationToken = default);
    Task AddAsync(AssetType assetType, CancellationToken cancellationToken = default);
    Task UpdateAsync(AssetType assetType, CancellationToken cancellationToken = default);
}
