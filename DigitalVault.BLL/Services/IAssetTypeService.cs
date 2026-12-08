using DigitalVault.BLL.DTOs;

namespace DigitalVault.BLL.Services;

public interface IAssetTypeService
{
    Task<IReadOnlyList<AssetTypeDto>> GetAllAsync(bool? isActive, CancellationToken cancellationToken = default);
    Task<AssetTypeDto> GetByIdAsync(int assetTypeId, CancellationToken cancellationToken = default);
    Task<AssetTypeDto> CreateAsync(CreateAssetTypeRequestDto dto, CancellationToken cancellationToken = default);
    Task<AssetTypeDto> UpdateAsync(int assetTypeId, UpdateAssetTypeRequestDto dto, CancellationToken cancellationToken = default);
    Task<AssetTypeDto> SetActiveAsync(int assetTypeId, bool isActive, CancellationToken cancellationToken = default);
}
