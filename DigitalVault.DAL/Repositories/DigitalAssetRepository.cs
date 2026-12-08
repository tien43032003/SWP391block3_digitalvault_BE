using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Repositories;

public class DigitalAssetRepository : IDigitalAssetRepository
{
    private readonly DigitalVaultDbContext _context;

    public DigitalAssetRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<DigitalAsset>> GetByVaultIdAsync(int vaultId, string? status, CancellationToken cancellationToken = default)
    {
        var query = _context.DigitalAssets
            .Include(a => a.AssetTypeNavigation)
            .Include(a => a.AssetCoOwners)
            .Include(a => a.BeneficiaryAssignments)
            .Include(a => a.AssetDocuments)
                .ThenInclude(d => d.UploadedByNavigation)
            .Where(a => a.VaultId == vaultId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(a => a.Status == status);
        }

        return await query
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public Task<DigitalAsset?> GetByIdWithVaultAsync(int assetId, CancellationToken cancellationToken = default)
        => _context.DigitalAssets
            .Include(a => a.Vault)
            .Include(a => a.AssetTypeNavigation)
            .FirstOrDefaultAsync(a => a.AssetId == assetId, cancellationToken);

    public Task<DigitalAsset?> GetByIdWithDetailsAsync(int assetId, CancellationToken cancellationToken = default)
        => _context.DigitalAssets
            .Include(a => a.Vault)
            .Include(a => a.AssetTypeNavigation)
            .Include(a => a.AssetCoOwners)
                .ThenInclude(co => co.User)
            .Include(a => a.AssetCoOwners)
                .ThenInclude(co => co.AddedByNavigation)
            .Include(a => a.BeneficiaryAssignments)
                .ThenInclude(ba => ba.Beneficiary)
            .Include(a => a.AssetDocuments)
                .ThenInclude(d => d.UploadedByNavigation)
            .Include(a => a.EncryptionKeys)
            .FirstOrDefaultAsync(a => a.AssetId == assetId, cancellationToken);

    public async Task AddAsync(DigitalAsset asset, CancellationToken cancellationToken = default)
    {
        await _context.DigitalAssets.AddAsync(asset, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(DigitalAsset asset, CancellationToken cancellationToken = default)
    {
        _context.DigitalAssets.Update(asset);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task RevokeWithChildrenAsync(DigitalAsset asset, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        asset.Status = "Revoked";
        asset.UpdatedAt = utcNow;

        var assignments = await _context.BeneficiaryAssignments
            .Where(ba => ba.AssetId == asset.AssetId && ba.Status == "Active")
            .ToListAsync(cancellationToken);

        foreach (var assignment in assignments)
        {
            assignment.Status = "Revoked";
            assignment.UpdatedAt = utcNow;
        }

        var documents = await _context.AssetDocuments
            .Where(d => d.AssetId == asset.AssetId && d.Status == "Active")
            .ToListAsync(cancellationToken);

        foreach (var doc in documents)
        {
            doc.Status = "Revoked";
        }

        var keys = await _context.EncryptionKeys
            .Where(k => k.AssetId == asset.AssetId && k.Status == "Active")
            .ToListAsync(cancellationToken);

        foreach (var key in keys)
        {
            key.Status = "Revoked";
        }

        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
