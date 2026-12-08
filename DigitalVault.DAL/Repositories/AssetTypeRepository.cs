using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Repositories;

public class AssetTypeRepository : IAssetTypeRepository
{
    private readonly DigitalVaultDbContext _context;

    public AssetTypeRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<AssetType>> GetAllAsync(bool? isActive, CancellationToken cancellationToken = default)
    {
        var query = _context.AssetTypes.AsNoTracking().AsQueryable();

        if (isActive.HasValue)
        {
            query = query.Where(t => t.IsActive == isActive.Value);
        }

        return await query
            .OrderBy(t => t.TypeName)
            .ToListAsync(cancellationToken);
    }

    public Task<AssetType?> GetByIdAsync(int assetTypeId, CancellationToken cancellationToken = default)
        => _context.AssetTypes.FirstOrDefaultAsync(t => t.AssetTypeId == assetTypeId, cancellationToken);

    public Task<AssetType?> GetByCodeAsync(string typeCode, CancellationToken cancellationToken = default)
        => _context.AssetTypes.FirstOrDefaultAsync(t => t.TypeCode.ToUpper() == typeCode.ToUpper(), cancellationToken);

    public async Task AddAsync(AssetType assetType, CancellationToken cancellationToken = default)
    {
        await _context.AssetTypes.AddAsync(assetType, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(AssetType assetType, CancellationToken cancellationToken = default)
    {
        _context.AssetTypes.Update(assetType);
        await _context.SaveChangesAsync(cancellationToken);
    }
}
