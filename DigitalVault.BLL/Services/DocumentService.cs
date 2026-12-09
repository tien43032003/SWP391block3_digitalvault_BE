using DigitalVault.BLL.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace DigitalVault.BLL.Services;

public class DocumentService : IDocumentService
{
    private readonly ISigningKeyService _signingKeyService;
    private readonly ICurrentUserService _currentUserService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DocumentService> _logger;

    public DocumentService(
        ISigningKeyService signingKeyService,
        ICurrentUserService currentUserService,
        IConfiguration configuration,
        ILogger<DocumentService> logger)
    {
        _signingKeyService = signingKeyService;
        _currentUserService = currentUserService;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<DocumentUploadResult> UploadDocumentAsync(
        int userId,
        byte[] content,
        byte[]? signature = null,
        CancellationToken cancellationToken = default)
    {
        var result = new DocumentUploadResult();
        
        try
        {
            // Tạo protected document
            var protectedDocument = new ProtectedDocument
            {
                Content = content,
                Signature = signature
            };

            // Lấy cấu hình requireSignature
            var requireSignature = _configuration.GetValue<bool>("Security:RequireSignature", true);
            
            // Kiểm tra chữ ký
            var isAccepted = DocumentProtection.Accepts(
                protectedDocument, 
                userId, 
                _signingKeyService,
                requireSignature);

            if (!isAccepted && requireSignature)
            {
                result.Success = false;
                result.ErrorMessage = DocumentProtection.GenerateErrorMessage(userId, _signingKeyService);
                result.SignatureValid = false;
                
                _logger.LogWarning("Document upload rejected for user {UserId}: {ErrorMessage}", 
                    userId, result.ErrorMessage);
                return result;
            }

            // Lưu document (trong thực tế sẽ lưu vào database/storage)
            // Ở đây tôi chỉ minh họa
            var documentId = await SaveDocumentToStorageAsync(content, cancellationToken);
            
            // Lưu thông tin chữ ký nếu có
            if (protectedDocument.SignerPublicKey != null)
            {
                await SaveSignatureInfoAsync(documentId, protectedDocument.SignerPublicKey, cancellationToken);
            }

            result.Success = true;
            result.DocumentId = documentId;
            result.SignatureValid = isAccepted;
            result.SignerPublicKey = protectedDocument.SignerPublicKey;

            _logger.LogInformation("Document {DocumentId} uploaded by user {UserId}. Signature valid: {SignatureValid}",
                documentId, userId, isAccepted);

            return result;
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = $"Lỗi khi tải lên tài liệu: {ex.Message}";
            
            _logger.LogError(ex, "Error uploading document for user {UserId}", userId);
            return result;
        }
    }

    public async Task<DocumentVerificationResult> VerifyDocumentAsync(
        int documentId,
        CancellationToken cancellationToken = default)
    {
        var result = new DocumentVerificationResult();
        
        try
        {
            // Lấy document từ storage (trong thực tế)
            var (content, signerPublicKey, signerCertificate) = await GetDocumentFromStorageAsync(documentId, cancellationToken);
            
            if (content == null)
            {
                result.ErrorMessage = "Không tìm thấy tài liệu";
                return result;
            }

            // Tạo protected document để verify
            var protectedDocument = new ProtectedDocument
            {
                Content = content,
                SignerPublicKey = signerPublicKey,
                SignerCertificate = signerCertificate
            };

            // Lấy signature từ storage (trong thực tế)
            var signature = await GetSignatureFromStorageAsync(documentId, cancellationToken);
            protectedDocument.Signature = signature;

            // Kiểm tra chữ ký
            result.IsValid = DocumentProtection.Verify(protectedDocument);
            
            if (result.IsValid)
            {
                result.VerifiedAt = DateTime.UtcNow;
                
                if (!string.IsNullOrEmpty(signerPublicKey))
                {
                    result.VerifiedBy = "UserKey";
                }
                else if (!string.IsNullOrEmpty(signerCertificate))
                {
                    result.VerifiedBy = "Certificate";
                }
                
                _logger.LogInformation("Document {DocumentId} verified successfully. Verified by: {VerifiedBy}",
                    documentId, result.VerifiedBy);
            }
            else
            {
                result.ErrorMessage = "Chữ ký không hợp lệ";
                _logger.LogWarning("Document {DocumentId} verification failed", documentId);
            }

            return result;
        }
        catch (Exception ex)
        {
            result.ErrorMessage = $"Lỗi khi kiểm tra tài liệu: {ex.Message}";
            _logger.LogError(ex, "Error verifying document {DocumentId}", documentId);
            return result;
        }
    }

    // Các phương thức giả lập cho storage (trong thực tế sẽ tích hợp với DAL)
    private async Task<int> SaveDocumentToStorageAsync(byte[] content, CancellationToken cancellationToken)
    {
        await Task.Delay(100, cancellationToken); // Giả lập lưu
        return new Random().Next(1000, 9999);
    }

    private async Task SaveSignatureInfoAsync(int documentId, string signerPublicKey, CancellationToken cancellationToken)
    {
        await Task.Delay(50, cancellationToken); // Giả lập lưu
        _logger.LogDebug("Saved signature info for document {DocumentId}", documentId);
    }

    private async Task<(byte[]? content, string? signerPublicKey, string? signerCertificate)> 
        GetDocumentFromStorageAsync(int documentId, CancellationToken cancellationToken)
    {
        await Task.Delay(100, cancellationToken); // Giả lập đọc
        
        // Trả về dữ liệu giả lập
        var content = Encoding.UTF8.GetBytes("Sample document content");
        string? signerPublicKey = null;
        string? signerCertificate = null;
        
        // Giả lập: 50% có signerPublicKey, 30% có signerCertificate
        var random = new Random();
        if (random.Next(0, 100) < 50)
        {
            // Giả lập public key
            signerPublicKey = "-----BEGIN PUBLIC KEY-----\nMIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEA...\n-----END PUBLIC KEY-----";
        }
        else if (random.Next(0, 100) < 80) // 30% của 50% còn lại
        {
            // Giả lập certificate
            signerCertificate = "-----BEGIN CERTIFICATE-----\nMIIDDTCCAfWgAwIBAgIJAJ8...\n-----END CERTIFICATE-----";
        }
        
        return (content, signerPublicKey, signerCertificate);
    }

    private async Task<byte[]?> GetSignatureFromStorageAsync(int documentId, CancellationToken cancellationToken)
    {
        await Task.Delay(50, cancellationToken); // Giả lập đọc
        
        // Giả lập: 70% có signature
        var random = new Random();
        if (random.Next(0, 100) < 70)
        {
            // Trả về signature giả lập
            return new byte[256]; // RSA 2048-bit signature size
        }
        
        return null;
    }
}

// Helper class để đơn giản hóa
public static class Encoding
{
    public static System.Text.Encoding UTF8 => System.Text.Encoding.UTF8;
}