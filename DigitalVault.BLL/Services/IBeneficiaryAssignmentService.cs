using DigitalVault.BLL.DTOs;

namespace DigitalVault.BLL.Services;

public interface IBeneficiaryAssignmentService
{
    Task<AssetBeneficiariesResponseDto> GetByAssetIdAsync(int assetId, string? status, CancellationToken cancellationToken = default);
    Task<BeneficiaryAssignmentDto> CreateAsync(int assetId, CreateBeneficiaryAssignmentRequestDto dto, CancellationToken cancellationToken = default);
    Task<BeneficiaryAssignmentDto> UpdateAsync(int assignmentId, UpdateBeneficiaryAssignmentRequestDto dto, CancellationToken cancellationToken = default);
    Task<BeneficiaryAssignmentDto> RevokeAsync(int assignmentId, CancellationToken cancellationToken = default);
}
