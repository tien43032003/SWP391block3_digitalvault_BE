using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Repositories;

public class AssetDocumentRepository : IAssetDocumentRepository
{
    private readonly DigitalVaultDbContext _context;

    public AssetDocumentRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<AssetDocument>> GetByAssetIdAsync(int assetId, string? status, CancellationToken cancellationToken = default)
    {
        var query = _context.AssetDocuments
            .Include(d => d.UploadedByNavigation)
            .Where(d => d.AssetId == assetId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(d => d.Status == status);
        }

        return await query
            .OrderByDescending(d => d.UploadedAt)
            .ToListAsync(cancellationToken);
    }

    public Task<AssetDocument?> GetByIdWithAssetAndVaultAsync(int documentId, CancellationToken cancellationToken = default)
        => _context.AssetDocuments
            .Include(d => d.UploadedByNavigation)
            .Include(d => d.Asset)
                .ThenInclude(a => a.Vault)
            .FirstOrDefaultAsync(d => d.DocumentId == documentId, cancellationToken);

    public async Task<IReadOnlyList<string>> GetActiveStoragePathsByOwnerAsync(int ownerId, CancellationToken cancellationToken = default)
        => await _context.AssetDocuments
            .Where(d => d.Status == "Active" && d.Asset.Vault.OwnerId == ownerId)
            .Select(d => d.StoragePath)
            .ToListAsync(cancellationToken);

    public Task<EncryptionKey?> GetActiveKeyByAssetIdAsync(int assetId, CancellationToken cancellationToken = default)
        => _context.EncryptionKeys
            .Where(k => k.AssetId == assetId && k.Status == "Active")
            .OrderByDescending(k => k.KeyVersion)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<EncryptionKey?> GetKeyByIdAsync(int keyId, CancellationToken cancellationToken = default)
        => _context.EncryptionKeys.FirstOrDefaultAsync(k => k.KeyId == keyId, cancellationToken);

    public async Task<int> GetNextKeyVersionAsync(int assetId, CancellationToken cancellationToken = default)
    {
        var maxVersion = await _context.EncryptionKeys
            .Where(k => k.AssetId == assetId)
            .MaxAsync(k => (int?)k.KeyVersion, cancellationToken);

        return (maxVersion ?? 0) + 1;
    }

    public async Task AddKeyAsync(EncryptionKey key, CancellationToken cancellationToken = default)
    {
        await _context.EncryptionKeys.AddAsync(key, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task AddDocumentAsync(AssetDocument document, CancellationToken cancellationToken = default)
    {
        await _context.AssetDocuments.AddAsync(document, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateDocumentAsync(AssetDocument document, CancellationToken cancellationToken = default)
    {
        _context.AssetDocuments.Update(document);
        await _context.SaveChangesAsync(cancellationToken);
    }
}
