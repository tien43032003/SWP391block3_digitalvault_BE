using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface IHandoverRequestRepository
{
    Task<IReadOnlyList<HandoverRequest>> GetByOwnerIdAsync(int ownerId, int? vaultId, string? status, CancellationToken cancellationToken = default);
    Task<HandoverRequest?> GetByIdWithDetailsAsync(int requestId, CancellationToken cancellationToken = default);
    Task<bool> HasOpenRequestForVaultAsync(int vaultId, CancellationToken cancellationToken = default);
    Task<ExecutorAssignment?> GetLatestAssignedExecutorAsync(int vaultId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BeneficiaryAssignment>> GetActiveAssignmentsByVaultAsync(int vaultId, CancellationToken cancellationToken = default);
    Task AddWithCasesAsync(HandoverRequest request, IReadOnlyList<HandoverCase> cases, CancellationToken cancellationToken = default);
    Task CancelWithCasesAsync(HandoverRequest request, CancellationToken cancellationToken = default);
}
