using DigitalVault.BLL.DTOs;

namespace DigitalVault.BLL.Services;

public interface IAssetCoOwnerService
{
    Task<IReadOnlyList<AssetCoOwnerDto>> GetByAssetIdAsync(int assetId, string? status, CancellationToken cancellationToken = default);
    Task<AssetCoOwnerDto> AddAsync(int assetId, CreateAssetCoOwnerRequestDto dto, CancellationToken cancellationToken = default);
    Task<AssetCoOwnerDto> UpdateAsync(int coOwnerId, UpdateAssetCoOwnerRequestDto dto, CancellationToken cancellationToken = default);
    Task<AssetCoOwnerDto> RevokeAsync(int coOwnerId, CancellationToken cancellationToken = default);
}
