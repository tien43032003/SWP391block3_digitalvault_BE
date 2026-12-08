using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface IProofOfLifeRepository
{
    Task<ProofOfLife?> GetByUserIdAsync(int userId, CancellationToken cancellationToken = default);
    Task<ProofOfLife?> GetByIdAsync(int checkId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProofOfLife>> GetDueOrGracePeriodSchedulesAsync(DateTime utcNow, CancellationToken cancellationToken = default);
    Task AddAsync(ProofOfLife entity, CancellationToken cancellationToken = default);
    Task UpdateAsync(ProofOfLife entity, CancellationToken cancellationToken = default);
}
