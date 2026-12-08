using DigitalVault.BLL.Common;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Exceptions;
using DigitalVault.BLL.Interfaces;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public class DigitalAssetService : IDigitalAssetService
{
    private readonly IOwnerContextService _ownerContext;
    private readonly IDigitalAssetRepository _assetRepository;

    public DigitalAssetService(IOwnerContextService ownerContext, IDigitalAssetRepository assetRepository)
    {
        _ownerContext = ownerContext;
        _assetRepository = assetRepository;
    }

    public async Task<IReadOnlyList<DigitalAssetSummaryDto>> GetByVaultIdAsync(int vaultId, string? status, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        await _ownerContext.GetOwnedVaultAsync(vaultId, ownerId, requireActive: false, cancellationToken);

        var assets = await _assetRepository.GetByVaultIdAsync(vaultId, status, cancellationToken);
        return assets.Select(MapToSummaryDto).ToList();
    }

    public async Task<DigitalAssetDetailDto> GetByIdAsync(int assetId, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var asset = await _assetRepository.GetByIdWithDetailsAsync(assetId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy tài sản với mã {assetId}.");

        if (asset.Vault.OwnerId != ownerId)
        {
            throw new ForbiddenException("Bạn không có quyền truy cập tài sản này.");
        }

        var activeAssignments = asset.BeneficiaryAssignments
            .Where(ba => ba.Status == DomainStatuses.Assignment.Active)
            .ToList();

        return new DigitalAssetDetailDto
        {
            AssetId = asset.AssetId,
            VaultId = asset.VaultId,
            AssetName = asset.AssetName,
            AssetType = asset.AssetType,
            Description = asset.Description,
            Status = asset.Status,
            CreatedAt = asset.CreatedAt,
            UpdatedAt = asset.UpdatedAt,
            ActiveBeneficiaryCount = activeAssignments.Count,
            ActiveDocumentCount = asset.AssetDocuments.Count(d => d.Status == DomainStatuses.Document.Active),
            TotalActiveAllocation = activeAssignments.Sum(ba => ba.Allocation),
            Beneficiaries = asset.BeneficiaryAssignments
                .OrderByDescending(ba => ba.CreatedAt)
                .Select(ba => new BeneficiaryAssignmentDto
                {
                    AssignmentId = ba.AssignmentId,
                    AssetId = ba.AssetId,
                    BeneficiaryId = ba.BeneficiaryId,
                    BeneficiaryName = ba.Beneficiary.FullName,
                    BeneficiaryEmail = ba.Beneficiary.Email,
                    Allocation = ba.Allocation,
                    Status = ba.Status,
                    CreatedAt = ba.CreatedAt,
                    UpdatedAt = ba.UpdatedAt
                })
                .ToList(),
            Documents = asset.AssetDocuments
                .OrderByDescending(d => d.UploadedAt)
                .Select(d => new AssetDocumentDto
                {
                    DocumentId = d.DocumentId,
                    AssetId = d.AssetId,
                    FileName = d.FileName,
                    FileType = d.FileType,
                    FileHash = d.FileHash,
                    IsEncrypted = d.IsEncrypted,
                    UploadedBy = d.UploadedBy,
                    UploadedByName = d.UploadedByNavigation?.FullName ?? string.Empty,
                    Status = d.Status,
                    UploadedAt = d.UploadedAt
                })
                .ToList()
        };
    }

    public async Task<DigitalAssetSummaryDto> CreateAsync(int vaultId, CreateDigitalAssetRequestDto dto, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        await _ownerContext.GetOwnedVaultAsync(vaultId, ownerId, requireActive: true, cancellationToken);

        var now = DateTime.UtcNow;
        var asset = new DigitalAsset
        {
            VaultId = vaultId,
            AssetName = dto.AssetName.Trim(),
            AssetType = dto.AssetType.Trim(),
            Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim(),
            Status = DomainStatuses.Asset.Active,
            CreatedAt = now,
            UpdatedAt = now
        };

        await _assetRepository.AddAsync(asset, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "CREATE_ASSET", "DIGITAL_ASSETS", asset.AssetId, cancellationToken: cancellationToken);

        return MapToSummaryDto(asset);
    }

    public async Task<DigitalAssetSummaryDto> UpdateAsync(int assetId, UpdateDigitalAssetRequestDto dto, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var asset = await _ownerContext.GetOwnedAssetAsync(
            assetId,
            ownerId,
            requireActiveVault: true,
            requireActiveAsset: true,
            cancellationToken);

        asset.AssetName = dto.AssetName.Trim();
        asset.AssetType = dto.AssetType.Trim();
        asset.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
        asset.UpdatedAt = DateTime.UtcNow;

        await _assetRepository.UpdateAsync(asset, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "UPDATE_ASSET", "DIGITAL_ASSETS", asset.AssetId, cancellationToken: cancellationToken);

        var detailed = await _assetRepository.GetByIdWithDetailsAsync(asset.AssetId, cancellationToken) ?? asset;
        return MapToSummaryDto(detailed);
    }

    public async Task<DigitalAssetSummaryDto> RevokeAsync(int assetId, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var asset = await _ownerContext.GetOwnedAssetAsync(
            assetId,
            ownerId,
            requireActiveVault: true,
            requireActiveAsset: false,
            cancellationToken);

        if (string.Equals(asset.Status, DomainStatuses.Asset.Revoked, StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException("Tài sản đã được thu hồi trước đó.");
        }

        await _assetRepository.RevokeWithChildrenAsync(asset, DateTime.UtcNow, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "REVOKE_ASSET", "DIGITAL_ASSETS", asset.AssetId, cancellationToken: cancellationToken);

        var detailed = await _assetRepository.GetByIdWithDetailsAsync(asset.AssetId, cancellationToken) ?? asset;
        return MapToSummaryDto(detailed);
    }

    private static DigitalAssetSummaryDto MapToSummaryDto(DigitalAsset asset)
        => new()
        {
            AssetId = asset.AssetId,
            VaultId = asset.VaultId,
            AssetName = asset.AssetName,
            AssetType = asset.AssetType,
            Description = asset.Description,
            Status = asset.Status,
            CreatedAt = asset.CreatedAt,
            UpdatedAt = asset.UpdatedAt,
            ActiveBeneficiaryCount = asset.BeneficiaryAssignments.Count(ba => ba.Status == DomainStatuses.Assignment.Active),
            ActiveDocumentCount = asset.AssetDocuments.Count(d => d.Status == DomainStatuses.Document.Active)
        };
}
