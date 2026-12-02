using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface IVaultRepository
{
    Task<IReadOnlyList<Vault>> GetByOwnerIdAsync(int ownerId, string? status, CancellationToken cancellationToken = default);
    Task<Vault?> GetByIdAsync(int vaultId, CancellationToken cancellationToken = default);
    Task<Vault?> GetByIdWithDetailsAsync(int vaultId, CancellationToken cancellationToken = default);
    Task<int> CountNonClosedByOwnerAsync(int ownerId, CancellationToken cancellationToken = default);
    Task<bool> HasInProgressHandoverAsync(int vaultId, CancellationToken cancellationToken = default);
    Task AddAsync(Vault vault, CancellationToken cancellationToken = default);
    Task UpdateAsync(Vault vault, CancellationToken cancellationToken = default);
    Task CloseVaultAsync(Vault vault, CancellationToken cancellationToken = default);
}
