using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Repositories;

public class VaultRepository : IVaultRepository
{
    private readonly DigitalVaultDbContext _context;

    public VaultRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<Vault>> GetByOwnerIdAsync(int ownerId, string? status, CancellationToken cancellationToken = default)
    {
        var query = _context.DigitalVaults
            .Include(v => v.DigitalAssets)
            .Include(v => v.ExecutorAssignments)
                .ThenInclude(ea => ea.Executor)
            .Where(v => v.OwnerId == ownerId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(v => v.Status == status);
        }

        return await query
            .OrderByDescending(v => v.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public Task<Vault?> GetByIdAsync(int vaultId, CancellationToken cancellationToken = default)
        => _context.DigitalVaults.FirstOrDefaultAsync(v => v.VaultId == vaultId, cancellationToken);

    public Task<Vault?> GetByIdWithDetailsAsync(int vaultId, CancellationToken cancellationToken = default)
        => _context.DigitalVaults
            .Include(v => v.DigitalAssets)
            .Include(v => v.ExecutorAssignments)
                .ThenInclude(ea => ea.Executor)
            .Include(v => v.HandoverRequests)
            .FirstOrDefaultAsync(v => v.VaultId == vaultId, cancellationToken);

    public Task<int> CountNonClosedByOwnerAsync(int ownerId, CancellationToken cancellationToken = default)
        => _context.DigitalVaults.CountAsync(v => v.OwnerId == ownerId && v.Status != "Closed", cancellationToken);

    public Task<bool> HasInProgressHandoverAsync(int vaultId, CancellationToken cancellationToken = default)
        => _context.HandoverRequests.AnyAsync(
            hr => hr.VaultId == vaultId && (hr.Status == "Submitted" || hr.Status == "In_Progress"),
            cancellationToken);

    public async Task AddAsync(Vault vault, CancellationToken cancellationToken = default)
    {
        await _context.DigitalVaults.AddAsync(vault, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(Vault vault, CancellationToken cancellationToken = default)
    {
        _context.DigitalVaults.Update(vault);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task CloseVaultAsync(Vault vault, CancellationToken cancellationToken = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        // Auto-cancel any Draft handover requests on this vault when closing it
        var draftRequests = await _context.HandoverRequests
            .Include(hr => hr.HandoverCases)
            .Where(hr => hr.VaultId == vault.VaultId && hr.Status == "Draft")
            .ToListAsync(cancellationToken);

        foreach (var req in draftRequests)
        {
            req.Status = "Cancelled";
            foreach (var hc in req.HandoverCases)
            {
                if (hc.Status != "Completed" && hc.Status != "Cancelled")
                {
                    hc.Status = "Cancelled";
                }
            }
        }

        _context.DigitalVaults.Update(vault);
        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
