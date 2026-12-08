using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface IExecutorAssignmentRepository
{
    Task<List<ExecutorAssignment>> GetByExecutorIdAsync(int executorId, CancellationToken cancellationToken = default);
    Task<ExecutorAssignment?> GetByIdWithDetailsAsync(int assignmentId, CancellationToken cancellationToken = default);
    Task<ExecutorAssignment?> GetLatestForVaultExecutorAsync(int vaultId, int executorId, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
