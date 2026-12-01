using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace DigitalVault.DAL.Repositories;

public class BeneficiaryHandoverRepository : IBeneficiaryHandoverRepository
{
    private readonly DigitalVaultDbContext _context;

    public BeneficiaryHandoverRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public Task<List<HandoverCase>> GetCasesByBeneficiaryIdAsync(int beneficiaryId, CancellationToken cancellationToken = default)
        => _context.HandoverCases
            .AsNoTracking()
            .Include(c => c.Request)
                .ThenInclude(r => r.Vault)
                    .ThenInclude(v => v.Owner)
            .Include(c => c.Assignment)
                .ThenInclude(a => a.Asset)
            .Include(c => c.BeneficiaryReceipts)
            .Where(c => c.Assignment.BeneficiaryId == beneficiaryId)
            .OrderByDescending(c => c.HandoverId)
            .ToListAsync(cancellationToken);

    public Task<HandoverCase?> GetCaseByIdWithDetailsAsync(int handoverId, CancellationToken cancellationToken = default)
        => _context.HandoverCases
            .Include(c => c.Request)
                .ThenInclude(r => r.Vault)
                    .ThenInclude(v => v.Owner)
            .Include(c => c.Assignment)
                .ThenInclude(a => a.Beneficiary)
            .Include(c => c.Assignment)
                .ThenInclude(a => a.Asset)
                    .ThenInclude(asset => asset.AssetDocuments)
            .Include(c => c.BeneficiaryReceipts)
            .FirstOrDefaultAsync(c => c.HandoverId == handoverId, cancellationToken);

    public async Task<AssetDocument?> GetAssetDocumentForCaseAsync(int handoverId, int documentId, CancellationToken cancellationToken = default)
    {
        var assetId = await _context.HandoverCases
            .AsNoTracking()
            .Where(c => c.HandoverId == handoverId)
            .Select(c => (int?)c.Assignment.AssetId)
            .FirstOrDefaultAsync(cancellationToken);

        if (assetId is null)
        {
            return null;
        }

        return await _context.AssetDocuments
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.DocumentId == documentId && d.AssetId == assetId.Value && d.Status == "Active", cancellationToken);
    }

    public Task<bool> HasReceiptAsync(int handoverId, int beneficiaryId, CancellationToken cancellationToken = default)
        => _context.BeneficiaryReceipts
            .AsNoTracking()
            .AnyAsync(r => r.HandoverId == handoverId && r.BeneficiaryId == beneficiaryId, cancellationToken);

    public async Task AddReceiptAsync(BeneficiaryReceipt receipt, CancellationToken cancellationToken = default)
        => await _context.BeneficiaryReceipts.AddAsync(receipt, cancellationToken);

    public async Task<bool> AreAllCasesCompletedForRequestAsync(int requestId, CancellationToken cancellationToken = default)
        => !await _context.HandoverCases
            .AsNoTracking()
            .AnyAsync(c => c.RequestId == requestId && c.Status != "Completed", cancellationToken);

    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
        => _context.Database.BeginTransactionAsync(cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        => _context.SaveChangesAsync(cancellationToken);
}
