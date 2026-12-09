using DigitalVault.BLL.DTOs;

namespace DigitalVault.BLL.Services;

public interface IDocumentService
{
    Task<DocumentUploadResult> UploadDocumentAsync(
        int userId,
        byte[] content,
        byte[]? signature = null,
        CancellationToken cancellationToken = default);
    
    Task<DocumentVerificationResult> VerifyDocumentAsync(
        int documentId,
        CancellationToken cancellationToken = default);
}

public class DocumentUploadResult
{
    public bool Success { get; set; }
    public int DocumentId { get; set; }
    public string? ErrorMessage { get; set; }
    public bool SignatureValid { get; set; }
    public string? SignerPublicKey { get; set; }
}

public class DocumentVerificationResult
{
    public bool IsValid { get; set; }
    public string? VerifiedBy { get; set; } // "UserKey" | "Certificate" | null
    public DateTime? VerifiedAt { get; set; }
    public string? ErrorMessage { get; set; }
}