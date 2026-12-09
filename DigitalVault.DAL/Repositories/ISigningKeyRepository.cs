using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface ISigningKeyRepository
{
    Task<UserSigningKey?> GetActiveKeyByUserIdAsync(int userId, CancellationToken cancellationToken = default);
    Task<UserSigningKey?> GetKeyByIdAsync(int keyId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<UserSigningKey>> GetKeysByUserIdAsync(int userId, CancellationToken cancellationToken = default);
    Task<UserSigningKey> CreateKeyAsync(UserSigningKey key, CancellationToken cancellationToken = default);
    Task UpdateKeyAsync(UserSigningKey key, CancellationToken cancellationToken = default);
    Task<bool> HasActiveKeyAsync(int userId, CancellationToken cancellationToken = default);
    Task<int> CountActiveKeysByUserIdAsync(int userId, CancellationToken cancellationToken = default);
}