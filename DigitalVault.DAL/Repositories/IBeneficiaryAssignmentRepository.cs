using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface IBeneficiaryAssignmentRepository
{
    Task<IReadOnlyList<BeneficiaryAssignment>> GetByAssetIdAsync(int assetId, string? status, CancellationToken cancellationToken = default);
    Task<BeneficiaryAssignment?> GetByIdWithAssetAndVaultAsync(int assignmentId, CancellationToken cancellationToken = default);
    Task<bool> HasActiveAssignmentAsync(int assetId, int beneficiaryId, CancellationToken cancellationToken = default);
    Task<decimal> GetTotalActiveAllocationAsync(int assetId, int? excludeAssignmentId, CancellationToken cancellationToken = default);
    Task<bool> HasNonCancelledHandoverCasesAsync(int assignmentId, CancellationToken cancellationToken = default);
    Task AddAsync(BeneficiaryAssignment assignment, CancellationToken cancellationToken = default);
    Task UpdateAsync(BeneficiaryAssignment assignment, CancellationToken cancellationToken = default);
}
