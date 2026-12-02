using DigitalVault.BLL.DTOs;

namespace DigitalVault.BLL.Services;

public interface IVaultService
{
    Task<IReadOnlyList<VaultDto>> GetMyVaultsAsync(string? status, CancellationToken cancellationToken = default);
    Task<VaultDetailDto> GetMyVaultByIdAsync(int vaultId, CancellationToken cancellationToken = default);
    Task<VaultDto> CreateVaultAsync(CreateVaultRequestDto dto, CancellationToken cancellationToken = default);
    Task<VaultDto> UpdateVaultAsync(int vaultId, UpdateVaultRequestDto dto, CancellationToken cancellationToken = default);
    Task<VaultDto> CloseVaultAsync(int vaultId, CancellationToken cancellationToken = default);
}
