using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace DigitalVault.DAL.Repositories;

public class HandoverRequestRepository : IHandoverRequestRepository
{
    private readonly DigitalVaultDbContext _context;

    public HandoverRequestRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public Task<List<HandoverRequest>> GetByExecutorIdAsync(int executorId, string? status, CancellationToken cancellationToken = default)
    {
        var query = _context.HandoverRequests
            .AsNoTracking()
            .Include(r => r.Vault)
            .Include(r => r.Executor)
            .Include(r => r.HandoverDocuments)
            .Where(r => r.ExecutorId == executorId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(r => r.Status == status);
        }

        return query
            .OrderByDescending(r => r.InitiatedAt)
            .ToListAsync(cancellationToken);
    }

    public Task<List<HandoverRequest>> GetByStatusAsync(string? status, CancellationToken cancellationToken = default)
    {
        var query = _context.HandoverRequests
            .AsNoTracking()
            .Include(r => r.Vault)
            .Include(r => r.Executor)
            .Include(r => r.HandoverDocuments)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(r => r.Status == status);
        }

        return query
            .OrderByDescending(r => r.SubmittedAt ?? r.InitiatedAt)
            .ToListAsync(cancellationToken);
    }

    public Task<HandoverRequest?> GetByIdWithDetailsAsync(int requestId, CancellationToken cancellationToken = default)
        => _context.HandoverRequests
            .Include(r => r.Vault)
                .ThenInclude(v => v.Owner)
            .Include(r => r.Executor)
            .Include(r => r.HandoverDocuments)
            .Include(r => r.LegalVerifications)
                .ThenInclude(v => v.Verifier)
            .Include(r => r.HandoverCases)
                .ThenInclude(c => c.Assignment)
                    .ThenInclude(a => a.Beneficiary)
            .Include(r => r.HandoverCases)
                .ThenInclude(c => c.Assignment)
                    .ThenInclude(a => a.Asset)
            .FirstOrDefaultAsync(r => r.RequestId == requestId, cancellationToken);

    public Task<HandoverDocument?> GetDocumentByIdAsync(int requestId, int documentId, CancellationToken cancellationToken = default)
        => _context.HandoverDocuments
            .FirstOrDefaultAsync(d => d.RequestId == requestId && d.HandoverDocumentId == documentId, cancellationToken);

    public async Task AddDocumentAsync(HandoverDocument document, CancellationToken cancellationToken = default)
        => await _context.HandoverDocuments.AddAsync(document, cancellationToken);

    public void RemoveDocument(HandoverDocument document)
        => _context.HandoverDocuments.Remove(document);

    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
        => _context.Database.BeginTransactionAsync(cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        => _context.SaveChangesAsync(cancellationToken);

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

    public async Task<IReadOnlyList<Vault>> GetActiveVaultsForAutoHandoverAsync(int ownerId, CancellationToken cancellationToken = default)
        => await _context.DigitalVaults
            .Where(v => v.OwnerId == ownerId
                        && v.Status == "Active"
                        && !v.HandoverRequests.Any(hr => hr.Status == "Draft"
                                                         || hr.Status == "Submitted"
                                                         || hr.Status == "In_Progress"
                                                         || hr.Status == "Need_More_Info"
                                                         || hr.Status == "Approved"
                                                         || hr.Status == "Completed"))
            .ToListAsync(cancellationToken);

    public async Task<HandoverRequest?> CreateAutoInactivityRequestAsync(
        int vaultId,
        int executorId,
        int checkId,
        IReadOnlyList<int> assignmentIds,
        CancellationToken cancellationToken = default)
    {
        if (assignmentIds.Count == 0)
        {
            return null;
        }

        if (await HasOpenRequestForVaultAsync(vaultId, cancellationToken))
        {
            return null;
        }

        var now = DateTime.UtcNow;
        var request = new HandoverRequest
        {
            VaultId = vaultId,
            ExecutorId = executorId,
            TriggeredByCheckId = checkId,
            RequestType = "AutoInactivity",
            Status = "Draft",
            InitiatedAt = now
        };

        var cases = assignmentIds
            .Select(id => new HandoverCase
            {
                AssignmentId = id,
                Status = "In_Progress"
            })
            .ToList();

        await AddWithCasesAsync(request, cases, cancellationToken);
        return await GetByIdWithDetailsAsync(request.RequestId, cancellationToken) ?? request;
    }
}
