using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Repositories;

public class SigningKeyRepository : ISigningKeyRepository
{
    private readonly DigitalVaultDbContext _dbContext;

    public SigningKeyRepository(DigitalVaultDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<UserSigningKey?> GetActiveKeyByUserIdAsync(int userId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.UserSigningKeys
            .Where(k => k.UserId == userId && k.Status == SigningKeyStatus.Active)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<UserSigningKey?> GetKeyByIdAsync(int keyId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.UserSigningKeys
            .FirstOrDefaultAsync(k => k.KeyId == keyId, cancellationToken);
    }

    public async Task<IReadOnlyList<UserSigningKey>> GetKeysByUserIdAsync(int userId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.UserSigningKeys
            .Where(k => k.UserId == userId)
            .OrderByDescending(k => k.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<UserSigningKey> CreateKeyAsync(UserSigningKey key, CancellationToken cancellationToken = default)
    {
        _dbContext.UserSigningKeys.Add(key);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return key;
    }

    public async Task UpdateKeyAsync(UserSigningKey key, CancellationToken cancellationToken = default)
    {
        _dbContext.UserSigningKeys.Update(key);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> HasActiveKeyAsync(int userId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.UserSigningKeys
            .AnyAsync(k => k.UserId == userId && k.Status == SigningKeyStatus.Active, cancellationToken);
    }

    public async Task<int> CountActiveKeysByUserIdAsync(int userId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.UserSigningKeys
            .CountAsync(k => k.UserId == userId && k.Status == SigningKeyStatus.Active, cancellationToken);
    }
}