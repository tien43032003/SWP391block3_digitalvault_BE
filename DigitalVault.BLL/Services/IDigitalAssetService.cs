using DigitalVault.BLL.DTOs;

namespace DigitalVault.BLL.Services;

public interface IDigitalAssetService
{
    Task<IReadOnlyList<DigitalAssetSummaryDto>> GetByVaultIdAsync(int vaultId, string? status, CancellationToken cancellationToken = default);
    Task<DigitalAssetDetailDto> GetByIdAsync(int assetId, CancellationToken cancellationToken = default);
    Task<DigitalAssetSummaryDto> CreateAsync(int vaultId, CreateDigitalAssetRequestDto dto, CancellationToken cancellationToken = default);
    Task<DigitalAssetSummaryDto> UpdateAsync(int assetId, UpdateDigitalAssetRequestDto dto, CancellationToken cancellationToken = default);
    Task<DigitalAssetSummaryDto> RevokeAsync(int assetId, CancellationToken cancellationToken = default);
}
