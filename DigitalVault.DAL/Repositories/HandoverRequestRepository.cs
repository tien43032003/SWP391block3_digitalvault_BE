using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Repositories;

public class HandoverRequestRepository : IHandoverRequestRepository
{
    private readonly DigitalVaultDbContext _context;

    public HandoverRequestRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<HandoverRequest>> GetByOwnerIdAsync(int ownerId, int? vaultId, string? status, CancellationToken cancellationToken = default)
    {
        var query = _context.HandoverRequests
            .Include(hr => hr.Vault)
            .Include(hr => hr.Executor)
            .Include(hr => hr.HandoverCases)
                .ThenInclude(hc => hc.Assignment)
                    .ThenInclude(a => a.Beneficiary)
            .Include(hr => hr.HandoverCases)
                .ThenInclude(hc => hc.Assignment)
                    .ThenInclude(a => a.Asset)
            .Where(hr => hr.Vault.OwnerId == ownerId);

        if (vaultId.HasValue)
        {
            query = query.Where(hr => hr.VaultId == vaultId.Value);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(hr => hr.Status == status);
        }

        return await query
            .OrderByDescending(hr => hr.InitiatedAt)
            .ToListAsync(cancellationToken);
    }

    public Task<HandoverRequest?> GetByIdWithDetailsAsync(int requestId, CancellationToken cancellationToken = default)
        => _context.HandoverRequests
            .Include(hr => hr.Vault)
            .Include(hr => hr.Executor)
            .Include(hr => hr.HandoverCases)
                .ThenInclude(hc => hc.Assignment)
                    .ThenInclude(a => a.Beneficiary)
            .Include(hr => hr.HandoverCases)
                .ThenInclude(hc => hc.Assignment)
                    .ThenInclude(a => a.Asset)
            .FirstOrDefaultAsync(hr => hr.RequestId == requestId, cancellationToken);

    public Task<bool> HasOpenRequestForVaultAsync(int vaultId, CancellationToken cancellationToken = default)
        => _context.HandoverRequests.AnyAsync(
            hr => hr.VaultId == vaultId
                  && (hr.Status == "Draft" || hr.Status == "Submitted" || hr.Status == "In_Progress"),
            cancellationToken);

    public Task<ExecutorAssignment?> GetLatestAssignedExecutorAsync(int vaultId, CancellationToken cancellationToken = default)
        => _context.ExecutorAssignments
            .Include(ea => ea.Executor)
                .ThenInclude(e => e.Roles)
            .Include(ea => ea.Executor)
                .ThenInclude(e => e.Authentications)
            .Where(ea => ea.VaultId == vaultId
                         && (ea.Status == "Accepted"
                             || ea.Status == "Active"
                             || ea.Status == "AutoAssigned"))
            .OrderByDescending(ea => ea.AssignedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<BeneficiaryAssignment>> GetActiveAssignmentsByVaultAsync(int vaultId, CancellationToken cancellationToken = default)
        => await _context.BeneficiaryAssignments
            .Include(ba => ba.Beneficiary)
            .Include(ba => ba.Asset)
            .Where(ba => ba.Status == "Active"
                         && ba.Asset.VaultId == vaultId
                         && ba.Asset.Status == "Active")
            .ToListAsync(cancellationToken);

    public async Task AddWithCasesAsync(HandoverRequest request, IReadOnlyList<HandoverCase> cases, CancellationToken cancellationToken = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        await _context.HandoverRequests.AddAsync(request, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);

        if (cases.Count > 0)
        {
            foreach (var handoverCase in cases)
            {
                handoverCase.RequestId = request.RequestId;
            }

            await _context.HandoverCases.AddRangeAsync(cases, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task CancelWithCasesAsync(HandoverRequest request, CancellationToken cancellationToken = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        request.Status = "Cancelled";
        foreach (var handoverCase in request.HandoverCases)
        {
            if (handoverCase.Status != "Completed" && handoverCase.Status != "Cancelled")
            {
                handoverCase.Status = "Cancelled";
            }
        }

        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
