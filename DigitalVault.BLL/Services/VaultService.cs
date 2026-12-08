using DigitalVault.BLL.Common;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Exceptions;
using DigitalVault.BLL.Interfaces;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public class VaultService : IVaultService
{
    private readonly IOwnerContextService _ownerContext;
    private readonly IVaultRepository _vaultRepository;
    private readonly IUserRepository _userRepository;
    private readonly ISystemConfigRepository _systemConfigRepository;

    public VaultService(
        IOwnerContextService ownerContext,
        IVaultRepository vaultRepository,
        IUserRepository userRepository,
        ISystemConfigRepository systemConfigRepository)
    {
        _ownerContext = ownerContext;
        _vaultRepository = vaultRepository;
        _userRepository = userRepository;
        _systemConfigRepository = systemConfigRepository;
    }

    public async Task<IReadOnlyList<VaultDto>> GetMyVaultsAsync(string? status, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var vaults = await _vaultRepository.GetByOwnerIdAsync(ownerId, status, cancellationToken);
        return vaults.Select(MapToDto).ToList();
    }

    public async Task<VaultDetailDto> GetMyVaultByIdAsync(int vaultId, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var vault = await _vaultRepository.GetByIdWithDetailsAsync(vaultId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy kho với mã {vaultId}.");

        if (vault.OwnerId != ownerId)
        {
            throw new ForbiddenException("Bạn không có quyền xem kho này.");
        }

        var assignedExecutor = GetActiveExecutorAssignment(vault);
        return new VaultDetailDto
        {
            VaultId = vault.VaultId,
            OwnerId = vault.OwnerId,
            VaultName = vault.VaultName,
            Description = vault.Description,
            Status = vault.Status,
            CreatedAt = vault.CreatedAt,
            UpdatedAt = vault.UpdatedAt,
            AssetCount = vault.DigitalAssets.Count(a => a.Status == DomainStatuses.Asset.Active),
            AssignedExecutorId = assignedExecutor?.ExecutorId,
            AssignedExecutorName = assignedExecutor?.Executor?.FullName,
            Assets = vault.DigitalAssets
                .OrderByDescending(a => a.CreatedAt)
                .Select(a => new DigitalAssetSummaryDto
                {
                    AssetId = a.AssetId,
                    VaultId = a.VaultId,
                    AssetTypeId = a.AssetTypeId,
                    AssetName = a.AssetName,
                    AssetType = a.AssetType,
                    MetadataJson = a.MetadataJson,
                    Description = a.Description,
                    Status = a.Status,
                    CreatedAt = a.CreatedAt,
                    UpdatedAt = a.UpdatedAt
                })
                .ToList()
        };
    }

    public async Task<VaultDto> CreateVaultAsync(CreateVaultRequestDto dto, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);

        var plan = await _userRepository.GetEffectivePlanAsync(ownerId, cancellationToken);
        var defaultMaxVaults = await _systemConfigRepository.GetIntValueAsync(SystemConfigKeys.HandoverMaxVaultsDefault, 1, cancellationToken);
        var maxVaults = plan?.MaxVaults ?? defaultMaxVaults;
        var currentActiveCount = await _vaultRepository.CountNonClosedByOwnerAsync(ownerId, cancellationToken);

        if (currentActiveCount >= maxVaults)
        {
            throw new BadRequestException($"Bạn đã đạt giới hạn tối đa {maxVaults} kho của gói dịch vụ hiện tại.");
        }

        var now = DateTime.UtcNow;
        var vault = new Vault
        {
            OwnerId = ownerId,
            VaultName = dto.VaultName.Trim(),
            Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim(),
            Status = DomainStatuses.Vault.Active,
            CreatedAt = now,
            UpdatedAt = now
        };

        await _vaultRepository.AddAsync(vault, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "CREATE_VAULT", "DIGITAL_VAULTS", vault.VaultId, cancellationToken: cancellationToken);

        return MapToDto(vault);
    }

    public async Task<VaultDto> UpdateVaultAsync(int vaultId, UpdateVaultRequestDto dto, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var vault = await _ownerContext.GetOwnedVaultAsync(vaultId, ownerId, requireActive: true, cancellationToken);

        vault.VaultName = dto.VaultName.Trim();
        vault.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
        vault.UpdatedAt = DateTime.UtcNow;

        await _vaultRepository.UpdateAsync(vault, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "UPDATE_VAULT", "DIGITAL_VAULTS", vault.VaultId, cancellationToken: cancellationToken);

        var detailed = await _vaultRepository.GetByIdWithDetailsAsync(vault.VaultId, cancellationToken) ?? vault;
        return MapToDto(detailed);
    }

    public async Task<VaultDto> CloseVaultAsync(int vaultId, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var vault = await _ownerContext.GetOwnedVaultAsync(vaultId, ownerId, requireActive: false, cancellationToken);

        if (string.Equals(vault.Status, DomainStatuses.Vault.Closed, StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException("Kho đã được đóng trước đó.");
        }

        if (await _vaultRepository.HasInProgressHandoverAsync(vaultId, cancellationToken))
        {
            throw new ConflictException("Không thể đóng kho khi đang có hồ sơ bàn giao đang xử lý.");
        }

        vault.Status = DomainStatuses.Vault.Closed;
        vault.UpdatedAt = DateTime.UtcNow;

        await _vaultRepository.CloseVaultAsync(vault, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "CLOSE_VAULT", "DIGITAL_VAULTS", vault.VaultId, cancellationToken: cancellationToken);

        var detailed = await _vaultRepository.GetByIdWithDetailsAsync(vault.VaultId, cancellationToken) ?? vault;
        return MapToDto(detailed);
    }

    private static VaultDto MapToDto(Vault vault)
    {
        var assignedExecutor = GetActiveExecutorAssignment(vault);
        return new VaultDto
        {
            VaultId = vault.VaultId,
            OwnerId = vault.OwnerId,
            VaultName = vault.VaultName,
            Description = vault.Description,
            Status = vault.Status,
            CreatedAt = vault.CreatedAt,
            UpdatedAt = vault.UpdatedAt,
            AssetCount = vault.DigitalAssets.Count(a => a.Status == DomainStatuses.Asset.Active),
            AssignedExecutorId = assignedExecutor?.ExecutorId,
            AssignedExecutorName = assignedExecutor?.Executor?.FullName
        };
    }

    private static ExecutorAssignment? GetActiveExecutorAssignment(Vault vault)
        => vault.ExecutorAssignments
            .Where(ea => ea.Status == DomainStatuses.ExecutorAssignment.Accepted
                         || ea.Status == DomainStatuses.ExecutorAssignment.Active)
            .OrderByDescending(ea => ea.AssignedAt)
            .FirstOrDefault();
}
