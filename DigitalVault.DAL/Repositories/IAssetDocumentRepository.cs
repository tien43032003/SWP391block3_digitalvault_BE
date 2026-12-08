using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface IAssetDocumentRepository
{
    Task<IReadOnlyList<AssetDocument>> GetByAssetIdAsync(int assetId, string? status, CancellationToken cancellationToken = default);
    Task<AssetDocument?> GetByIdWithAssetAndVaultAsync(int documentId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> GetActiveStoragePathsByOwnerAsync(int ownerId, CancellationToken cancellationToken = default);
    Task<EncryptionKey?> GetActiveKeyByAssetIdAsync(int assetId, CancellationToken cancellationToken = default);
    Task<EncryptionKey?> GetKeyByIdAsync(int keyId, CancellationToken cancellationToken = default);
    Task<int> GetNextKeyVersionAsync(int assetId, CancellationToken cancellationToken = default);
    Task AddKeyAsync(EncryptionKey key, CancellationToken cancellationToken = default);
    Task AddDocumentAsync(AssetDocument document, CancellationToken cancellationToken = default);
    Task UpdateDocumentAsync(AssetDocument document, CancellationToken cancellationToken = default);
}
