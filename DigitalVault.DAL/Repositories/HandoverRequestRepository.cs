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
}
