using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore.Storage;

namespace DigitalVault.DAL.Repositories;

public interface IHandoverRequestRepository
{
    // Executor & Verifier workflow methods
    Task<List<HandoverRequest>> GetByExecutorIdAsync(int executorId, string? status, CancellationToken cancellationToken = default);
    Task<List<HandoverRequest>> GetByStatusAsync(string? status, CancellationToken cancellationToken = default);
    Task<HandoverRequest?> GetByIdWithDetailsAsync(int requestId, CancellationToken cancellationToken = default);
    Task<HandoverDocument?> GetDocumentByIdAsync(int requestId, int documentId, CancellationToken cancellationToken = default);
    Task AddDocumentAsync(HandoverDocument document, CancellationToken cancellationToken = default);
    void RemoveDocument(HandoverDocument document);
    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);

    // Owner handover draft & cancel methods
    Task<IReadOnlyList<HandoverRequest>> GetByOwnerIdAsync(int ownerId, int? vaultId, string? status, CancellationToken cancellationToken = default);
    Task<bool> HasOpenRequestForVaultAsync(int vaultId, CancellationToken cancellationToken = default);
    Task<ExecutorAssignment?> GetLatestAssignedExecutorAsync(int vaultId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BeneficiaryAssignment>> GetActiveAssignmentsByVaultAsync(int vaultId, CancellationToken cancellationToken = default);
    Task AddWithCasesAsync(HandoverRequest request, IReadOnlyList<HandoverCase> cases, CancellationToken cancellationToken = default);
    Task CancelWithCasesAsync(HandoverRequest request, CancellationToken cancellationToken = default);

    // System worker (Auto-Inactivity Handover) methods without ICurrentUserService
    Task<IReadOnlyList<Vault>> GetActiveVaultsForAutoHandoverAsync(int ownerId, CancellationToken cancellationToken = default);
    Task<HandoverRequest?> CreateAutoInactivityRequestAsync(
        int vaultId,
        int executorId,
        int checkId,
        IReadOnlyList<int> assignmentIds,
        CancellationToken cancellationToken = default);
}
