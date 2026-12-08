using DigitalVault.BLL.DTOs;

namespace DigitalVault.BLL.Services;

public interface IAssetDocumentService
{
    Task<IReadOnlyList<AssetDocumentDto>> GetByAssetIdAsync(int assetId, string? status, CancellationToken cancellationToken = default);
    Task<AssetDocumentDto> UploadAsync(UploadAssetDocumentCommand command, CancellationToken cancellationToken = default);
    Task<DownloadedDocumentDto> DownloadAsync(int documentId, CancellationToken cancellationToken = default);
    Task<AssetDocumentDto> RevokeAsync(int documentId, CancellationToken cancellationToken = default);
}
