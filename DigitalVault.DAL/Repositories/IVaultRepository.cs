using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface IVaultRepository
{
    // Auth / Identity methods
    Task<RefreshToken?> GetRefreshTokenAsync(string token, CancellationToken ct);
    Task<User?> User(int id, CancellationToken ct);
    Task<User?> LoginUser(string email, CancellationToken ct);
    Task<User?> UserByEmail(string email, CancellationToken ct);
    Task<User?> UserByPhone(string phone, CancellationToken ct);
    Task<User?> UserByIdentityNumber(string identityNumber, CancellationToken ct);
    Task<Role?> Role(string name, CancellationToken ct);
    Task Register(User user, string defaultRole, CancellationToken ct);
    void Add<T>(T entity) where T : class;
    Task Save(CancellationToken ct);

    // Owner Vault methods
    Task<IReadOnlyList<Vault>> GetByOwnerIdAsync(int ownerId, string? status, CancellationToken cancellationToken = default);
    Task<Vault?> GetByIdAsync(int vaultId, CancellationToken cancellationToken = default);
    Task<Vault?> GetByIdWithDetailsAsync(int vaultId, CancellationToken cancellationToken = default);
    Task<int> CountNonClosedByOwnerAsync(int ownerId, CancellationToken cancellationToken = default);
    Task<bool> HasInProgressHandoverAsync(int vaultId, CancellationToken cancellationToken = default);
    Task<bool> HasHandoverLockAsync(int vaultId, CancellationToken cancellationToken = default);
    Task AddAsync(Vault vault, CancellationToken cancellationToken = default);
    Task UpdateAsync(Vault vault, CancellationToken cancellationToken = default);
    Task CloseVaultAsync(Vault vault, CancellationToken cancellationToken = default);
}
