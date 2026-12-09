using DigitalVault.BLL.Common;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Exceptions;
using DigitalVault.BLL.Interfaces;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public class BeneficiaryAssignmentService : IBeneficiaryAssignmentService
{
    private const decimal MaxTotalAllocation = 100.00m;

    private readonly IOwnerContextService _ownerContext;
    private readonly IBeneficiaryAssignmentRepository _assignmentRepository;
    private readonly IUserRepository _userRepository;

    public BeneficiaryAssignmentService(
        IOwnerContextService ownerContext,
        IBeneficiaryAssignmentRepository assignmentRepository,
        IUserRepository userRepository)
    {
        _ownerContext = ownerContext;
        _assignmentRepository = assignmentRepository;
        _userRepository = userRepository;
    }

    public async Task<AssetBeneficiariesResponseDto> GetByAssetIdAsync(int assetId, string? status, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        await _ownerContext.GetOwnedAssetAsync(assetId, ownerId, cancellationToken: cancellationToken);

        var assignments = await _assignmentRepository.GetByAssetIdAsync(assetId, status, cancellationToken);
        var totalActive = await _assignmentRepository.GetTotalActiveAllocationAsync(assetId, null, cancellationToken);

        return new AssetBeneficiariesResponseDto
        {
            AssetId = assetId,
            TotalActiveAllocation = totalActive,
            RemainingAllocation = Math.Max(0m, MaxTotalAllocation - totalActive),
            Assignments = assignments.Select(MapToDto).ToList()
        };
    }

    public async Task<BeneficiaryAssignmentDto> CreateAsync(int assetId, CreateBeneficiaryAssignmentRequestDto dto, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        await _ownerContext.GetOwnedAssetAsync(
            assetId,
            ownerId,
            requireActiveVault: true,
            requireActiveAsset: true,
            cancellationToken);

        if (dto.BeneficiaryId == ownerId)
        {
            throw new BadRequestException("Chủ sở hữu không thể tự phân bổ tài sản cho chính mình.");
        }

        var beneficiary = await _userRepository.GetByIdWithRolesAsync(dto.BeneficiaryId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy người thụ hưởng với mã {dto.BeneficiaryId}.");

        if (!string.Equals(beneficiary.Status, DomainStatuses.User.Active, StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException("Tài khoản người thụ hưởng hiện không hoạt động.");
        }

        var hasBeneficiaryRole = beneficiary.Roles.Any(r =>
            string.Equals(r.RoleName, DomainStatuses.Role.Beneficiary, StringComparison.OrdinalIgnoreCase));

        if (!hasBeneficiaryRole)
        {
            throw new BadRequestException("Người dùng được chọn không có vai trò Beneficiary.");
        }

        if (await _assignmentRepository.HasActiveAssignmentAsync(assetId, dto.BeneficiaryId, cancellationToken))
        {
            throw new ConflictException("Người thụ hưởng này đã được phân bổ cho tài sản hiện tại.");
        }

        var currentTotal = await _assignmentRepository.GetTotalActiveAllocationAsync(assetId, null, cancellationToken);
        if (currentTotal + dto.Allocation > MaxTotalAllocation)
        {
            throw new BadRequestException(
                $"Tổng tỷ lệ phân bổ vượt quá 100%. Hiện tại đã phân bổ {currentTotal:0.##}%, còn lại {MaxTotalAllocation - currentTotal:0.##}%.");
        }

        var relationship = string.IsNullOrWhiteSpace(dto.RelationshipType) ? "Other" : dto.RelationshipType.Trim();
        var tier = dto.Tier ?? InferTier(relationship);
        var now = DateTime.UtcNow;
        var assignment = new BeneficiaryAssignment
        {
            AssetId = assetId,
            BeneficiaryId = dto.BeneficiaryId,
            Allocation = dto.Allocation,
            RelationshipType = relationship,
            Tier = tier,
            Status = DomainStatuses.Assignment.Active,
            CreatedAt = now,
            UpdatedAt = now
        };

        await _assignmentRepository.AddAsync(assignment, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "CREATE_BENEFICIARY_ASSIGNMENT", "BENEFICIARY_ASSIGNMENTS", assignment.AssignmentId, cancellationToken: cancellationToken);

        assignment.Beneficiary = beneficiary;
        return MapToDto(assignment);
    }

    public async Task<BeneficiaryAssignmentDto> UpdateAsync(int assignmentId, UpdateBeneficiaryAssignmentRequestDto dto, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var assignment = await GetOwnedAssignmentAsync(assignmentId, ownerId, requireActiveVaultAndAsset: true, cancellationToken);

        if (!string.Equals(assignment.Status, DomainStatuses.Assignment.Active, StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException("Không thể cập nhật phân bổ đã bị thu hồi.");
        }

        var otherTotal = await _assignmentRepository.GetTotalActiveAllocationAsync(assignment.AssetId, assignmentId, cancellationToken);
        if (otherTotal + dto.Allocation > MaxTotalAllocation)
        {
            throw new BadRequestException(
                $"Tổng tỷ lệ phân bổ vượt quá 100%. Các phân bổ khác đã chiếm {otherTotal:0.##}%, tối đa có thể đặt là {MaxTotalAllocation - otherTotal:0.##}%.");
        }

        assignment.Allocation = dto.Allocation;
        if (!string.IsNullOrWhiteSpace(dto.RelationshipType))
        {
            assignment.RelationshipType = dto.RelationshipType.Trim();
            if (!dto.Tier.HasValue)
            {
                assignment.Tier = InferTier(assignment.RelationshipType);
            }
        }
        if (dto.Tier.HasValue)
        {
            assignment.Tier = dto.Tier.Value;
        }
        assignment.UpdatedAt = DateTime.UtcNow;

        await _assignmentRepository.UpdateAsync(assignment, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "UPDATE_BENEFICIARY_ASSIGNMENT", "BENEFICIARY_ASSIGNMENTS", assignment.AssignmentId, cancellationToken: cancellationToken);

        return MapToDto(assignment);
    }

    public async Task<BeneficiaryAssignmentDto> RevokeAsync(int assignmentId, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var assignment = await GetOwnedAssignmentAsync(assignmentId, ownerId, requireActiveVaultAndAsset: false, cancellationToken);

        if (!string.Equals(assignment.Asset.Vault.Status, DomainStatuses.Vault.Active, StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException("Kho đã bị đóng, không thể thực hiện thu hồi phân bổ.");
        }

        if (string.Equals(assignment.Status, DomainStatuses.Assignment.Revoked, StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException("Phân bổ này đã được thu hồi trước đó.");
        }

        if (await _assignmentRepository.HasNonCancelledHandoverCasesAsync(assignmentId, cancellationToken))
        {
            throw new ConflictException("Không thể thu hồi phân bổ đang nằm trong hồ sơ bàn giao chưa bị hủy.");
        }

        assignment.Status = DomainStatuses.Assignment.Revoked;
        assignment.UpdatedAt = DateTime.UtcNow;

        await _assignmentRepository.UpdateAsync(assignment, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "REVOKE_BENEFICIARY_ASSIGNMENT", "BENEFICIARY_ASSIGNMENTS", assignment.AssignmentId, cancellationToken: cancellationToken);

        return MapToDto(assignment);
    }

    private async Task<BeneficiaryAssignment> GetOwnedAssignmentAsync(
        int assignmentId,
        int ownerId,
        bool requireActiveVaultAndAsset,
        CancellationToken cancellationToken)
    {
        var assignment = await _assignmentRepository.GetByIdWithAssetAndVaultAsync(assignmentId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy phân bổ với mã {assignmentId}.");

        if (assignment.Asset.Vault.OwnerId != ownerId)
        {
            throw new ForbiddenException("Bạn không có quyền thao tác trên phân bổ này.");
        }

        if (requireActiveVaultAndAsset)
        {
            if (!string.Equals(assignment.Asset.Vault.Status, DomainStatuses.Vault.Active, StringComparison.OrdinalIgnoreCase))
            {
                throw new BadRequestException("Kho đã bị đóng, không thể thay đổi phân bổ.");
            }

            if (!string.Equals(assignment.Asset.Status, DomainStatuses.Asset.Active, StringComparison.OrdinalIgnoreCase))
            {
                throw new BadRequestException("Tài sản đã bị thu hồi, không thể thay đổi phân bổ.");
            }
        }

        return assignment;
    }

    private static int InferTier(string relationshipType) => relationshipType.ToUpperInvariant() switch
    {
        "SPOUSE" or "PARENT" or "CHILD" => 1,
        "GRANDPARENT" or "SIBLING" or "GRANDCHILD" or "PARENTSIBLING" => 2,
        "GREATGRANDPARENT" or "UNCLEAUNT" or "NIECENEPHEW" or "AUNTUNCLE" => 3,
        _ => 4
    };

    private static BeneficiaryAssignmentDto MapToDto(BeneficiaryAssignment assignment)
        => new()
        {
            AssignmentId = assignment.AssignmentId,
            AssetId = assignment.AssetId,
            BeneficiaryId = assignment.BeneficiaryId,
            BeneficiaryName = assignment.Beneficiary.FullName,
            BeneficiaryEmail = assignment.Beneficiary.Email,
            Allocation = assignment.Allocation,
            RelationshipType = assignment.RelationshipType,
            Tier = assignment.Tier,
            Status = assignment.Status,
            CreatedAt = assignment.CreatedAt,
            UpdatedAt = assignment.UpdatedAt
        };
}
