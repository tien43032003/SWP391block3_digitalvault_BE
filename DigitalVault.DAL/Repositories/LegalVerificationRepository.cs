using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Repositories;

public class LegalVerificationRepository : ILegalVerificationRepository
{
    private readonly DigitalVaultDbContext _context;

    public LegalVerificationRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public async Task AddVerificationAsync(LegalVerification verification, CancellationToken cancellationToken = default)
        => await _context.LegalVerifications.AddAsync(verification, cancellationToken);

    public async Task AddDigitalSignatureAsync(DigitalSignature signature, CancellationToken cancellationToken = default)
        => await _context.DigitalSignatures.AddAsync(signature, cancellationToken);

    public Task<List<BeneficiaryAssignment>> GetActiveBeneficiaryAssignmentsByVaultAsync(int vaultId, CancellationToken cancellationToken = default)
        => _context.BeneficiaryAssignments
            .AsNoTracking()
            .Include(a => a.Asset)
            .Include(a => a.Beneficiary)
            .Where(a => a.Status == "Active"
                && a.Asset.VaultId == vaultId
                && a.Asset.Status == "Active")
            .ToListAsync(cancellationToken);

    public async Task AddHandoverCasesAsync(IEnumerable<HandoverCase> handoverCases, CancellationToken cancellationToken = default)
        => await _context.HandoverCases.AddRangeAsync(handoverCases, cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        => _context.SaveChangesAsync(cancellationToken);
}
