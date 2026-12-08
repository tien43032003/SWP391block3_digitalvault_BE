using DigitalVault.BLL.Common;
using DigitalVault.BLL.Exceptions;
using DigitalVault.BLL.Interfaces;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public class OwnerContextService : IOwnerContextService
{
    private readonly ICurrentUserService _currentUserService;
    private readonly IUserRepository _userRepository;
    private readonly IVaultRepository _vaultRepository;
    private readonly IDigitalAssetRepository _assetRepository;
    private readonly IAuditLogRepository _auditLogRepository;

    public OwnerContextService(
        ICurrentUserService currentUserService,
        IUserRepository userRepository,
        IVaultRepository vaultRepository,
        IDigitalAssetRepository assetRepository,
        IAuditLogRepository auditLogRepository)
    {
        _currentUserService = currentUserService;
        _userRepository = userRepository;
        _vaultRepository = vaultRepository;
        _assetRepository = assetRepository;
        _auditLogRepository = auditLogRepository;
    }

    public async Task<int> GetCurrentOwnerIdAsync(CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId
            ?? throw new UnauthorizedException("Không xác định được người dùng hiện tại. Vui lòng đăng nhập hoặc truyền header X-User-Id.");

        var user = await _userRepository.GetByIdWithRolesAsync(userId, cancellationToken)
            ?? throw new UnauthorizedException("Người dùng không tồn tại.");

        if (!string.Equals(user.Status, DomainStatuses.User.Active, StringComparison.OrdinalIgnoreCase))
        {
            throw new ForbiddenException("Tài khoản người dùng hiện không hoạt động.");
        }

        var isOwner = user.Roles.Any(r =>
            string.Equals(r.RoleName, DomainStatuses.Role.Owner, StringComparison.OrdinalIgnoreCase));

        if (!isOwner)
        {
            throw new ForbiddenException("Chỉ người dùng có vai trò Owner mới được phép thực hiện thao tác này.");
        }

        return user.UserId;
    }

    public async Task<Vault> GetOwnedVaultAsync(int vaultId, int ownerId, bool requireActive = false, CancellationToken cancellationToken = default)
    {
        var vault = await _vaultRepository.GetByIdAsync(vaultId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy kho với mã {vaultId}.");

        if (vault.OwnerId != ownerId)
        {
            throw new ForbiddenException("Bạn không có quyền truy cập kho này.");
        }

        if (requireActive && !string.Equals(vault.Status, DomainStatuses.Vault.Active, StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException("Kho đã bị đóng, không thể thực hiện thay đổi.");
        }

        if (requireActive && await _vaultRepository.HasHandoverLockAsync(vaultId, cancellationToken))
        {
            throw new ConflictException("Kho đã vào trạng thái bàn giao hoặc hoàn tất, không thể chỉnh sửa hoặc thu hồi tài sản và khóa mã hóa.");
        }

        return vault;
    }

    public async Task<DigitalAsset> GetOwnedAssetAsync(
        int assetId,
        int ownerId,
        bool requireActiveVault = false,
        bool requireActiveAsset = false,
        CancellationToken cancellationToken = default)
    {
        var asset = await _assetRepository.GetByIdWithVaultAsync(assetId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy tài sản với mã {assetId}.");

        if (asset.Vault.OwnerId != ownerId)
        {
            throw new ForbiddenException("Bạn không có quyền truy cập tài sản này.");
        }

        if (requireActiveVault && !string.Equals(asset.Vault.Status, DomainStatuses.Vault.Active, StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException("Kho chứa tài sản đã bị đóng, không thể thực hiện thao tác này.");
        }

        if (requireActiveVault && await _vaultRepository.HasHandoverLockAsync(asset.VaultId, cancellationToken))
        {
            throw new ConflictException("Kho đã vào trạng thái bàn giao hoặc hoàn tất, không thể chỉnh sửa hoặc thu hồi tài sản, tài liệu và khóa mã hóa.");
        }

        if (requireActiveAsset && !string.Equals(asset.Status, DomainStatuses.Asset.Active, StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException("Tài sản đã bị thu hồi, không thể thực hiện thao tác này.");
        }

        return asset;
    }

    public Task LogAuditAsync(
        int userId,
        string action,
        string entityType,
        int? entityId,
        string result = "Success",
        CancellationToken cancellationToken = default)
    {
        var log = new AuditLog
        {
            UserId = userId,
            Action = Truncate(action, 100),
            EntityType = Truncate(entityType, 50),
            EntityId = entityId,
            Timestamp = DateTime.UtcNow,
            Ipaddress = _currentUserService.IpAddress is null ? null : Truncate(_currentUserService.IpAddress, 45),
            Result = Truncate(result, 20)
        };

        return _auditLogRepository.AddAsync(log, cancellationToken);
    }

    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength];
}
