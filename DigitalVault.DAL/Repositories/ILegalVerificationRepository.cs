using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface ILegalVerificationRepository
{
    Task AddVerificationAsync(LegalVerification verification, CancellationToken cancellationToken = default);
    Task AddDigitalSignatureAsync(DigitalSignature signature, CancellationToken cancellationToken = default);
    Task<List<BeneficiaryAssignment>> GetActiveBeneficiaryAssignmentsByVaultAsync(int vaultId, CancellationToken cancellationToken = default);
    Task AddHandoverCasesAsync(IEnumerable<HandoverCase> handoverCases, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
