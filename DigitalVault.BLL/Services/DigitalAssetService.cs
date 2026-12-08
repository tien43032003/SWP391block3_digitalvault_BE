using System.Text.Json;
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
    private readonly IAssetTypeRepository _assetTypeRepository;

    public DigitalAssetService(
        IOwnerContextService ownerContext,
        IDigitalAssetRepository assetRepository,
        IAssetTypeRepository assetTypeRepository)
    {
        _ownerContext = ownerContext;
        _assetRepository = assetRepository;
        _assetTypeRepository = assetTypeRepository;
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

        var activeCoOwners = asset.AssetCoOwners
            .Where(co => co.Status == DomainStatuses.Assignment.Active)
            .ToList();

        return new DigitalAssetDetailDto
        {
            AssetId = asset.AssetId,
            VaultId = asset.VaultId,
            AssetTypeId = asset.AssetTypeId,
            AssetTypeCode = asset.AssetTypeNavigation?.TypeCode,
            AssetName = asset.AssetName,
            AssetType = asset.AssetType,
            MetadataJson = asset.MetadataJson,
            Description = asset.Description,
            Status = asset.Status,
            CreatedAt = asset.CreatedAt,
            UpdatedAt = asset.UpdatedAt,
            ActiveBeneficiaryCount = activeAssignments.Count,
            ActiveCoOwnerCount = activeCoOwners.Count,
            ActiveDocumentCount = asset.AssetDocuments.Count(d => d.Status == DomainStatuses.Document.Active),
            Beneficiaries = asset.BeneficiaryAssignments
                .OrderByDescending(ba => ba.CreatedAt)
                .Select(ba => new BeneficiaryAssignmentDto
                {
                    AssignmentId = ba.AssignmentId,
                    AssetId = ba.AssetId,
                    BeneficiaryId = ba.BeneficiaryId,
                    BeneficiaryName = ba.Beneficiary.FullName,
                    BeneficiaryEmail = ba.Beneficiary.Email,
                    Status = ba.Status,
                    CreatedAt = ba.CreatedAt,
                    UpdatedAt = ba.UpdatedAt
                })
                .ToList(),
            CoOwners = asset.AssetCoOwners
                .OrderByDescending(co => co.CreatedAt)
                .Select(co => new AssetCoOwnerDto
                {
                    CoOwnerId = co.CoOwnerId,
                    AssetId = co.AssetId,
                    UserId = co.UserId,
                    UserName = co.User?.FullName ?? string.Empty,
                    UserEmail = co.User?.Email ?? string.Empty,
                    Role = co.Role,
                    PermissionLevel = co.PermissionLevel,
                    Status = co.Status,
                    Note = co.Note,
                    AddedBy = co.AddedBy,
                    AddedByName = co.AddedByNavigation?.FullName ?? string.Empty,
                    CreatedAt = co.CreatedAt,
                    UpdatedAt = co.UpdatedAt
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
                    FileSizeBytes = d.FileSizeBytes,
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

        var (resolvedTypeId, resolvedTypeLabel, resolvedTypeNav) = await ResolveAssetTypeAsync(dto.AssetTypeId, dto.AssetType, cancellationToken);
        ValidateOptionalJson(dto.MetadataJson);

        var now = DateTime.UtcNow;
        var asset = new DigitalAsset
        {
            VaultId = vaultId,
            AssetTypeId = resolvedTypeId,
            AssetName = dto.AssetName.Trim(),
            AssetType = resolvedTypeLabel,
            MetadataJson = string.IsNullOrWhiteSpace(dto.MetadataJson) ? null : dto.MetadataJson.Trim(),
            Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim(),
            Status = DomainStatuses.Asset.Active,
            CreatedAt = now,
            UpdatedAt = now
        };

        await _assetRepository.AddAsync(asset, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "CREATE_ASSET", "DIGITAL_ASSETS", asset.AssetId, cancellationToken: cancellationToken);

        asset.AssetTypeNavigation = resolvedTypeNav;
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

        var (resolvedTypeId, resolvedTypeLabel, _) = await ResolveAssetTypeAsync(dto.AssetTypeId, dto.AssetType, cancellationToken);
        ValidateOptionalJson(dto.MetadataJson);

        asset.AssetTypeId = resolvedTypeId;
        asset.AssetName = dto.AssetName.Trim();
        asset.AssetType = resolvedTypeLabel;
        asset.MetadataJson = string.IsNullOrWhiteSpace(dto.MetadataJson) ? null : dto.MetadataJson.Trim();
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

    private async Task<(int? AssetTypeId, string AssetTypeLabel, AssetType? AssetTypeNav)> ResolveAssetTypeAsync(
        int? assetTypeId,
        string? rawAssetType,
        CancellationToken cancellationToken)
    {
        if (assetTypeId.HasValue)
        {
            var matched = await _assetTypeRepository.GetByIdAsync(assetTypeId.Value, cancellationToken)
                ?? throw new NotFoundException($"Không tìm thấy loại tài sản với mã {assetTypeId.Value}.");

            if (!matched.IsActive)
            {
                throw new BadRequestException($"Loại tài sản '{matched.TypeName}' hiện đang bị tạm khóa.");
            }

            var label = string.IsNullOrWhiteSpace(rawAssetType) ? matched.TypeCode : rawAssetType.Trim();
            return (matched.AssetTypeId, label, matched);
        }

        if (string.IsNullOrWhiteSpace(rawAssetType))
        {
            throw new BadRequestException("Vui lòng chọn AssetTypeId hoặc nhập tên loại tài sản (AssetType).");
        }

        var trimmed = rawAssetType.Trim();
        var byCode = await _assetTypeRepository.GetByCodeAsync(trimmed, cancellationToken);
        if (byCode != null && byCode.IsActive)
        {
            return (byCode.AssetTypeId, trimmed, byCode);
        }

        return (null, trimmed, null);
    }

    private static void ValidateOptionalJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        try
        {
            using var _ = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new BadRequestException("MetadataJson không phải chuỗi JSON hợp lệ.");
        }
    }

    private static DigitalAssetSummaryDto MapToSummaryDto(DigitalAsset asset)
        => new()
        {
            AssetId = asset.AssetId,
            VaultId = asset.VaultId,
            AssetTypeId = asset.AssetTypeId,
            AssetTypeCode = asset.AssetTypeNavigation?.TypeCode,
            AssetName = asset.AssetName,
            AssetType = asset.AssetType,
            MetadataJson = asset.MetadataJson,
            Description = asset.Description,
            Status = asset.Status,
            CreatedAt = asset.CreatedAt,
            UpdatedAt = asset.UpdatedAt,
            ActiveBeneficiaryCount = asset.BeneficiaryAssignments.Count(ba => ba.Status == DomainStatuses.Assignment.Active),
            ActiveCoOwnerCount = asset.AssetCoOwners.Count(co => co.Status == DomainStatuses.Assignment.Active),
            ActiveDocumentCount = asset.AssetDocuments.Count(d => d.Status == DomainStatuses.Document.Active)
        };
}
