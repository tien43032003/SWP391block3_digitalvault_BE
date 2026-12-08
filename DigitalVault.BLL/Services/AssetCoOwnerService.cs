using DigitalVault.BLL.Common;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Exceptions;
using DigitalVault.BLL.Interfaces;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public class AssetCoOwnerService : IAssetCoOwnerService
{
    private static readonly HashSet<string> AllowedRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "CoOwner", "Editor", "Viewer"
    };

    private static readonly HashSet<string> AllowedPermissions = new(StringComparer.OrdinalIgnoreCase)
    {
        "Read", "Edit", "Manage"
    };

    private readonly IOwnerContextService _ownerContext;
    private readonly IAssetCoOwnerRepository _coOwnerRepository;
    private readonly IUserRepository _userRepository;

    public AssetCoOwnerService(
        IOwnerContextService ownerContext,
        IAssetCoOwnerRepository coOwnerRepository,
        IUserRepository userRepository)
    {
        _ownerContext = ownerContext;
        _coOwnerRepository = coOwnerRepository;
        _userRepository = userRepository;
    }

    public async Task<IReadOnlyList<AssetCoOwnerDto>> GetByAssetIdAsync(int assetId, string? status, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        await _ownerContext.GetOwnedAssetAsync(assetId, ownerId, cancellationToken: cancellationToken);

        var items = await _coOwnerRepository.GetByAssetIdAsync(assetId, status, cancellationToken);
        return items.Select(MapToDto).ToList();
    }

    public async Task<AssetCoOwnerDto> AddAsync(int assetId, CreateAssetCoOwnerRequestDto dto, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        await _ownerContext.GetOwnedAssetAsync(assetId, ownerId, requireActiveVault: true, requireActiveAsset: true, cancellationToken);

        if (dto.UserId == ownerId)
        {
            throw new BadRequestException("Chủ sở hữu không thể tự thêm mình làm người đồng sở hữu.");
        }

        var user = await _userRepository.GetByIdWithRolesAsync(dto.UserId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy người dùng với mã {dto.UserId}.");

        if (!string.Equals(user.Status, DomainStatuses.User.Active, StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException("Tài khoản người đồng sở hữu hiện không hoạt động.");
        }

        if (await _coOwnerRepository.HasActiveCoOwnerAsync(assetId, dto.UserId, cancellationToken))
        {
            throw new ConflictException("Người dùng này đã là đồng sở hữu của tài sản hiện tại.");
        }

        var role = NormalizeRole(dto.Role);
        var permission = NormalizePermission(dto.PermissionLevel);
        var now = DateTime.UtcNow;

        var entity = new AssetCoOwner
        {
            AssetId = assetId,
            UserId = dto.UserId,
            Role = role,
            PermissionLevel = permission,
            Status = DomainStatuses.Assignment.Active,
            Note = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note.Trim(),
            AddedBy = ownerId,
            CreatedAt = now,
            UpdatedAt = now
        };

        await _coOwnerRepository.AddAsync(entity, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "ADD_ASSET_CO_OWNER", "ASSET_CO_OWNERS", entity.CoOwnerId, cancellationToken: cancellationToken);

        var created = await _coOwnerRepository.GetByIdWithAssetAndVaultAsync(entity.CoOwnerId, cancellationToken) ?? entity;
        return MapToDto(created);
    }

    public async Task<AssetCoOwnerDto> UpdateAsync(int coOwnerId, UpdateAssetCoOwnerRequestDto dto, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var entity = await GetOwnedCoOwnerAsync(coOwnerId, ownerId, requireActiveAsset: true, cancellationToken);

        if (!string.Equals(entity.Status, DomainStatuses.Assignment.Active, StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException("Không thể cập nhật quyền của người đồng sở hữu đã bị thu hồi.");
        }

        entity.Role = NormalizeRole(dto.Role);
        entity.PermissionLevel = NormalizePermission(dto.PermissionLevel);
        entity.Note = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note.Trim();
        entity.UpdatedAt = DateTime.UtcNow;

        await _coOwnerRepository.UpdateAsync(entity, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "UPDATE_ASSET_CO_OWNER", "ASSET_CO_OWNERS", entity.CoOwnerId, cancellationToken: cancellationToken);

        return MapToDto(entity);
    }

    public async Task<AssetCoOwnerDto> RevokeAsync(int coOwnerId, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var entity = await GetOwnedCoOwnerAsync(coOwnerId, ownerId, requireActiveAsset: false, cancellationToken);

        if (string.Equals(entity.Status, DomainStatuses.Assignment.Revoked, StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException("Người đồng sở hữu này đã bị thu hồi trước đó.");
        }

        entity.Status = DomainStatuses.Assignment.Revoked;
        entity.UpdatedAt = DateTime.UtcNow;

        await _coOwnerRepository.UpdateAsync(entity, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "REVOKE_ASSET_CO_OWNER", "ASSET_CO_OWNERS", entity.CoOwnerId, cancellationToken: cancellationToken);

        return MapToDto(entity);
    }

    private async Task<AssetCoOwner> GetOwnedCoOwnerAsync(int coOwnerId, int ownerId, bool requireActiveAsset, CancellationToken cancellationToken)
    {
        var entity = await _coOwnerRepository.GetByIdWithAssetAndVaultAsync(coOwnerId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy người đồng sở hữu với mã {coOwnerId}.");

        if (entity.Asset.Vault.OwnerId != ownerId)
        {
            throw new ForbiddenException("Bạn không có quyền thao tác trên người đồng sở hữu này.");
        }

        if (!string.Equals(entity.Asset.Vault.Status, DomainStatuses.Vault.Active, StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException("Kho đã bị đóng, không thể thay đổi người đồng sở hữu.");
        }

        if (requireActiveAsset && !string.Equals(entity.Asset.Status, DomainStatuses.Asset.Active, StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException("Tài sản đã bị thu hồi, không thể thay đổi người đồng sở hữu.");
        }

        return entity;
    }

    private static string NormalizeRole(string? role)
    {
        var value = string.IsNullOrWhiteSpace(role) ? "CoOwner" : role.Trim();
        var match = AllowedRoles.FirstOrDefault(r => string.Equals(r, value, StringComparison.OrdinalIgnoreCase));
        return match ?? throw new BadRequestException("Role đồng sở hữu chỉ hỗ trợ: CoOwner, Editor, Viewer.");
    }

    private static string NormalizePermission(string? permission)
    {
        var value = string.IsNullOrWhiteSpace(permission) ? "Read" : permission.Trim();
        var match = AllowedPermissions.FirstOrDefault(p => string.Equals(p, value, StringComparison.OrdinalIgnoreCase));
        return match ?? throw new BadRequestException("PermissionLevel chỉ hỗ trợ: Read, Edit, Manage.");
    }

    private static AssetCoOwnerDto MapToDto(AssetCoOwner entity)
        => new()
        {
            CoOwnerId = entity.CoOwnerId,
            AssetId = entity.AssetId,
            UserId = entity.UserId,
            UserName = entity.User?.FullName ?? string.Empty,
            UserEmail = entity.User?.Email ?? string.Empty,
            Role = entity.Role,
            PermissionLevel = entity.PermissionLevel,
            Status = entity.Status,
            Note = entity.Note,
            AddedBy = entity.AddedBy,
            AddedByName = entity.AddedByNavigation?.FullName ?? string.Empty,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt
        };
}
