using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Repositories;

public class BeneficiaryAssignmentRepository : IBeneficiaryAssignmentRepository
{
    private readonly DigitalVaultDbContext _context;

    public BeneficiaryAssignmentRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<BeneficiaryAssignment>> GetByAssetIdAsync(int assetId, string? status, CancellationToken cancellationToken = default)
    {
        var query = _context.BeneficiaryAssignments
            .Include(ba => ba.Beneficiary)
            .Where(ba => ba.AssetId == assetId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(ba => ba.Status == status);
        }

        return await query
            .OrderBy(ba => ba.Tier)
            .ThenBy(ba => ba.AssignmentId)
            .ToListAsync(cancellationToken);
    }

    public Task<BeneficiaryAssignment?> GetByIdWithAssetAndVaultAsync(int assignmentId, CancellationToken cancellationToken = default)
        => _context.BeneficiaryAssignments
            .Include(ba => ba.Beneficiary)
            .Include(ba => ba.Asset)
                .ThenInclude(a => a.Vault)
            .FirstOrDefaultAsync(ba => ba.AssignmentId == assignmentId, cancellationToken);

    public Task<bool> HasActiveAssignmentAsync(int assetId, int beneficiaryId, CancellationToken cancellationToken = default)
        => _context.BeneficiaryAssignments.AnyAsync(
            ba => ba.AssetId == assetId && ba.BeneficiaryId == beneficiaryId && ba.Status == "Active",
            cancellationToken);

    public async Task<decimal> GetTotalActiveAllocationAsync(int assetId, int? excludeAssignmentId, CancellationToken cancellationToken = default)
    {
        var query = _context.BeneficiaryAssignments
            .Where(ba => ba.AssetId == assetId && ba.Status == "Active");

        if (excludeAssignmentId.HasValue)
        {
            query = query.Where(ba => ba.AssignmentId != excludeAssignmentId.Value);
        }

        return await query.SumAsync(ba => (decimal?)ba.Allocation, cancellationToken) ?? 0m;
    }

    public Task<bool> HasNonCancelledHandoverCasesAsync(int assignmentId, CancellationToken cancellationToken = default)
        => _context.HandoverCases.AnyAsync(
            hc => hc.AssignmentId == assignmentId && hc.Status != "Cancelled" && hc.Request.Status != "Cancelled",
            cancellationToken);

    public async Task AddAsync(BeneficiaryAssignment assignment, CancellationToken cancellationToken = default)
    {
        await _context.BeneficiaryAssignments.AddAsync(assignment, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(BeneficiaryAssignment assignment, CancellationToken cancellationToken = default)
    {
        _context.BeneficiaryAssignments.Update(assignment);
        await _context.SaveChangesAsync(cancellationToken);
    }
}
