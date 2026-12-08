using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Repositories;

public class AssetCoOwnerRepository : IAssetCoOwnerRepository
{
    private readonly DigitalVaultDbContext _context;

    public AssetCoOwnerRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<AssetCoOwner>> GetByAssetIdAsync(int assetId, string? status, CancellationToken cancellationToken = default)
    {
        var query = _context.AssetCoOwners
            .AsNoTracking()
            .Include(co => co.User)
            .Include(co => co.AddedByNavigation)
            .Where(co => co.AssetId == assetId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(co => co.Status == status);
        }

        return await query
            .OrderByDescending(co => co.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public Task<AssetCoOwner?> GetByIdWithAssetAndVaultAsync(int coOwnerId, CancellationToken cancellationToken = default)
        => _context.AssetCoOwners
            .Include(co => co.User)
            .Include(co => co.AddedByNavigation)
            .Include(co => co.Asset)
                .ThenInclude(a => a.Vault)
            .FirstOrDefaultAsync(co => co.CoOwnerId == coOwnerId, cancellationToken);

    public Task<bool> HasActiveCoOwnerAsync(int assetId, int userId, CancellationToken cancellationToken = default)
        => _context.AssetCoOwners.AnyAsync(
            co => co.AssetId == assetId && co.UserId == userId && co.Status == "Active",
            cancellationToken);

    public async Task AddAsync(AssetCoOwner coOwner, CancellationToken cancellationToken = default)
    {
        await _context.AssetCoOwners.AddAsync(coOwner, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(AssetCoOwner coOwner, CancellationToken cancellationToken = default)
    {
        _context.AssetCoOwners.Update(coOwner);
        await _context.SaveChangesAsync(cancellationToken);
    }
}
