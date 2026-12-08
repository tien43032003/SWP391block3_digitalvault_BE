using DigitalVault.BLL.Common;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Exceptions;
using DigitalVault.BLL.Interfaces;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public class AssetDocumentService : IAssetDocumentService
{
    private const long FallbackDefaultMaxStorageBytes = 1073741824L; // 1 GB
    private const long FallbackMaxFileSizeBytes = 26214400L; // 25 MB
    private const string FallbackAllowedExtensions = ".pdf,.png,.jpg,.jpeg,.txt,.docx,.json";
    private const string FallbackAllowedMimeTypes = "application/pdf,image/png,image/jpeg,text/plain,application/vnd.openxmlformats-officedocument.wordprocessingml.document,application/json";

    private readonly IOwnerContextService _ownerContext;
    private readonly IAssetDocumentRepository _documentRepository;
    private readonly IUserRepository _userRepository;
    private readonly ISystemConfigRepository _systemConfigRepository;
    private readonly IAssetTypeRepository _assetTypeRepository;
    private readonly IEncryptionService _encryptionService;
    private readonly DigitalVault.BLL.Interfaces.IFileStorageService _fileStorageService;

    public AssetDocumentService(
        IOwnerContextService ownerContext,
        IAssetDocumentRepository documentRepository,
        IUserRepository userRepository,
        ISystemConfigRepository systemConfigRepository,
        IAssetTypeRepository assetTypeRepository,
        IEncryptionService encryptionService,
        DigitalVault.BLL.Interfaces.IFileStorageService fileStorageService)
    {
        _ownerContext = ownerContext;
        _documentRepository = documentRepository;
        _userRepository = userRepository;
        _systemConfigRepository = systemConfigRepository;
        _assetTypeRepository = assetTypeRepository;
        _encryptionService = encryptionService;
        _fileStorageService = fileStorageService;
    }

    public async Task<IReadOnlyList<AssetDocumentDto>> GetByAssetIdAsync(int assetId, string? status, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        await _ownerContext.GetOwnedAssetAsync(assetId, ownerId, cancellationToken: cancellationToken);

        var documents = await _documentRepository.GetByAssetIdAsync(assetId, status, cancellationToken);
        return documents.Select(MapToDto).ToList();
    }

    public async Task<AssetDocumentDto> UploadAsync(UploadAssetDocumentCommand command, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var asset = await _ownerContext.GetOwnedAssetAsync(
            command.AssetId,
            ownerId,
            requireActiveVault: true,
            requireActiveAsset: true,
            cancellationToken);

        if (command.FileSize <= 0)
        {
            throw new BadRequestException("Tệp tin tải lên không được rỗng.");
        }

        var cleanFileName = Path.GetFileName(command.FileName)?.Trim();
        if (string.IsNullOrWhiteSpace(cleanFileName))
        {
            throw new BadRequestException("Tên tệp tin không hợp lệ.");
        }

        if (cleanFileName.Length > 255)
        {
            cleanFileName = cleanFileName[..255];
        }

        var plan = await _userRepository.GetEffectivePlanAsync(ownerId, cancellationToken);
        var defaultMaxStorage = await _systemConfigRepository.GetLongValueAsync(
            SystemConfigKeys.StorageDefaultMaxBytes,
            FallbackDefaultMaxStorageBytes,
            cancellationToken);
        var maxStorageBytes = plan?.MaxStorageBytes ?? defaultMaxStorage;
        var activePaths = await _documentRepository.GetActiveStoragePathsByOwnerAsync(ownerId, cancellationToken);
        var usedBytes = _fileStorageService.GetTotalSize(activePaths);

        if (usedBytes + command.FileSize > maxStorageBytes)
        {
            throw new BadRequestException("Dung lượng lưu trữ vượt quá hạn mức gói dịch vụ hiện tại.");
        }

        await ValidateUploadPolicyAsync(asset, cleanFileName, command.ContentType, command.FileSize, cancellationToken);

        var activeKey = await GetOrCreateActiveKeyAsync(asset.AssetId, cancellationToken);

        byte[] plaintext;
        using (var ms = new MemoryStream())
        {
            await command.ContentStream.CopyToAsync(ms, cancellationToken);
            plaintext = ms.ToArray();
        }

        if (plaintext.Length == 0)
        {
            throw new BadRequestException("Nội dung tệp tin rỗng.");
        }

        var encryptedBytes = _encryptionService.Encrypt(plaintext, activeKey.EncryptedKey, activeKey.KeyId);
        var relativePath = await _fileStorageService.SaveEncryptedFileAsync(
            asset.VaultId,
            asset.AssetId,
            cleanFileName,
            encryptedBytes,
            cancellationToken);

        var fileType = string.IsNullOrWhiteSpace(command.ContentType)
            ? "application/octet-stream"
            : command.ContentType.Trim();
        if (fileType.Length > 50)
        {
            fileType = fileType[..50];
        }

        var document = new AssetDocument
        {
            AssetId = asset.AssetId,
            FileName = cleanFileName,
            FileType = fileType,
            StoragePath = relativePath,
            FileSizeBytes = plaintext.Length,
            IsEncrypted = true,
            UploadedBy = ownerId,
            Status = DomainStatuses.Document.Active,
            UploadedAt = DateTime.UtcNow
        };

        await _documentRepository.AddDocumentAsync(document, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "UPLOAD_ENCRYPTED_DOCUMENT", "ASSET_DOCUMENTS", document.DocumentId, cancellationToken: cancellationToken);

        var uploader = await _userRepository.GetByIdWithRolesAsync(ownerId, cancellationToken);
        document.UploadedByNavigation = uploader!;
        return MapToDto(document);
    }

    public async Task<DownloadedDocumentDto> DownloadAsync(int documentId, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var document = await GetOwnedDocumentAsync(documentId, ownerId, cancellationToken);

        if (string.Equals(document.Status, DomainStatuses.Document.Revoked, StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException("Giấy tờ đã bị thu hồi, không thể tải xuống.");
        }

        var storedBytes = await _fileStorageService.ReadFileAsync(document.StoragePath, cancellationToken);
        byte[] content;

        if (document.IsEncrypted)
        {
            var keyId = _encryptionService.ExtractKeyId(storedBytes);
            var key = await _documentRepository.GetKeyByIdAsync(keyId, cancellationToken)
                ?? throw new NotFoundException("Không tìm thấy khóa giải mã cho giấy tờ này.");

            if (key.AssetId != document.AssetId)
            {
                throw new ForbiddenException("Khóa giải mã không khớp với tài sản.");
            }

            content = _encryptionService.Decrypt(storedBytes, key.EncryptedKey);
        }
        else
        {
            content = storedBytes;
        }

        await _ownerContext.LogAuditAsync(ownerId, "DOWNLOAD_DOCUMENT", "ASSET_DOCUMENTS", document.DocumentId, cancellationToken: cancellationToken);

        return new DownloadedDocumentDto
        {
            FileName = document.FileName,
            ContentType = string.IsNullOrWhiteSpace(document.FileType) ? "application/octet-stream" : document.FileType,
            Content = content
        };
    }

    public async Task<AssetDocumentDto> RevokeAsync(int documentId, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var document = await GetOwnedDocumentAsync(documentId, ownerId, cancellationToken);

        if (!string.Equals(document.Asset.Vault.Status, DomainStatuses.Vault.Active, StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException("Kho đã bị đóng, không thể thu hồi giấy tờ.");
        }

        if (string.Equals(document.Status, DomainStatuses.Document.Revoked, StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException("Giấy tờ này đã được thu hồi trước đó.");
        }

        document.Status = DomainStatuses.Document.Revoked;
        await _documentRepository.UpdateDocumentAsync(document, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "REVOKE_DOCUMENT", "ASSET_DOCUMENTS", document.DocumentId, cancellationToken: cancellationToken);

        return MapToDto(document);
    }

    private async Task<EncryptionKey> GetOrCreateActiveKeyAsync(int assetId, CancellationToken cancellationToken)
    {
        var existing = await _documentRepository.GetActiveKeyByAssetIdAsync(assetId, cancellationToken);
        if (existing != null)
        {
            return existing;
        }

        var nextVersion = await _documentRepository.GetNextKeyVersionAsync(assetId, cancellationToken);
        var newKey = new EncryptionKey
        {
            AssetId = assetId,
            EncryptedKey = _encryptionService.GenerateWrappedKey(),
            Algorithm = "AES-256",
            KeyVersion = nextVersion,
            Status = DomainStatuses.EncryptionKey.Active,
            CreatedAt = DateTime.UtcNow
        };

        await _documentRepository.AddKeyAsync(newKey, cancellationToken);
        return newKey;
    }

    private async Task<AssetDocument> GetOwnedDocumentAsync(int documentId, int ownerId, CancellationToken cancellationToken)
    {
        var document = await _documentRepository.GetByIdWithAssetAndVaultAsync(documentId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy giấy tờ với mã {documentId}.");

        if (document.Asset.Vault.OwnerId != ownerId)
        {
            throw new ForbiddenException("Bạn không có quyền truy cập giấy tờ này.");
        }

        return document;
    }

    private async Task ValidateUploadPolicyAsync(
        DigitalAsset asset,
        string cleanFileName,
        string? contentType,
        long fileSize,
        CancellationToken cancellationToken)
    {
        var assetType = asset.AssetTypeNavigation;
        if (assetType == null && asset.AssetTypeId.HasValue)
        {
            assetType = await _assetTypeRepository.GetByIdAsync(asset.AssetTypeId.Value, cancellationToken);
        }
        if (assetType == null && !string.IsNullOrWhiteSpace(asset.AssetType))
        {
            assetType = await _assetTypeRepository.GetByCodeAsync(asset.AssetType, cancellationToken);
        }

        var defaultMaxFileSize = await _systemConfigRepository.GetLongValueAsync(
            SystemConfigKeys.UploadMaxFileSizeBytes,
            FallbackMaxFileSizeBytes,
            cancellationToken);
        var effectiveMaxFileSize = assetType?.MaxFileSizeBytes ?? defaultMaxFileSize;
        if (effectiveMaxFileSize > 0 && fileSize > effectiveMaxFileSize)
        {
            throw new BadRequestException($"Kích thước tệp tin vượt quá giới hạn tối đa cho phép ({effectiveMaxFileSize} bytes).");
        }

        var allowedExtRaw = assetType != null && assetType.IsActive
            ? assetType.AllowedExtensions
            : await _systemConfigRepository.GetStringValueAsync(
                SystemConfigKeys.UploadDefaultAllowedExtensions,
                FallbackAllowedExtensions,
                cancellationToken);

        var allowedMimeRaw = assetType != null && assetType.IsActive
            ? assetType.AllowedMimeTypes
            : await _systemConfigRepository.GetStringValueAsync(
                SystemConfigKeys.UploadDefaultAllowedMimeTypes,
                FallbackAllowedMimeTypes,
                cancellationToken);

        var ext = Path.GetExtension(cleanFileName).ToLowerInvariant();
        var allowedExts = allowedExtRaw
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.StartsWith('.') ? e.ToLowerInvariant() : "." + e.ToLowerInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (allowedExts.Count > 0 && (string.IsNullOrWhiteSpace(ext) || !allowedExts.Contains(ext)))
        {
            throw new BadRequestException($"Định dạng tệp '{ext}' không được phép cho loại tài sản '{assetType?.TypeName ?? asset.AssetType}'. Cho phép: {string.Join(", ", allowedExts)}.");
        }

        var normalizedMime = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType.Trim().ToLowerInvariant();
        var allowedMimes = allowedMimeRaw
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(m => m.ToLowerInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (allowedMimes.Count > 0 && !string.Equals(normalizedMime, "application/octet-stream", StringComparison.OrdinalIgnoreCase) && !allowedMimes.Contains(normalizedMime))
        {
            throw new BadRequestException($"Kiểu nội dung MIME '{normalizedMime}' không được phép cho loại tài sản '{assetType?.TypeName ?? asset.AssetType}'.");
        }
    }

    private static AssetDocumentDto MapToDto(AssetDocument document)
        => new()
        {
            DocumentId = document.DocumentId,
            AssetId = document.AssetId,
            FileName = document.FileName,
            FileType = document.FileType,
            FileSizeBytes = document.FileSizeBytes,
            IsEncrypted = document.IsEncrypted,
            UploadedBy = document.UploadedBy,
            UploadedByName = document.UploadedByNavigation?.FullName ?? string.Empty,
            Status = document.Status,
            UploadedAt = document.UploadedAt
        };
}
