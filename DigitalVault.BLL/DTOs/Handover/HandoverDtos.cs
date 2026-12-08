using System.ComponentModel.DataAnnotations;

namespace DigitalVault.BLL.DTOs.Handover;

public class HandoverRequestSummaryDto
{
    public int RequestId { get; set; }
    public int VaultId { get; set; }
    public string VaultName { get; set; } = string.Empty;
    public int ExecutorId { get; set; }
    public string ExecutorName { get; set; } = string.Empty;
    public int? TriggeredByCheckId { get; set; }
    public string RequestType { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int DocumentCount { get; set; }
    public DateTime InitiatedAt { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}

public class HandoverRequestDetailDto : HandoverRequestSummaryDto
{
    public string OwnerName { get; set; } = string.Empty;
    public List<HandoverDocumentDto> Documents { get; set; } = [];
    public List<LegalVerificationDto> Verifications { get; set; } = [];
    public List<HandoverCaseSummaryDto> Cases { get; set; } = [];
}

public class HandoverDocumentDto
{
    public int HandoverDocumentId { get; set; }
    public int RequestId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string FileType { get; set; } = string.Empty;
    public string? FileHash { get; set; }
    public bool IsEncrypted { get; set; }
    public int UploadedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class LegalVerificationDto
{
    public int VerificationId { get; set; }
    public int RequestId { get; set; }
    public int VerifierId { get; set; }
    public string VerifierName { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? Comment { get; set; }
    public DateTime SubmittedAt { get; set; }
    public DateTime? ReviewedAt { get; set; }
}

public class HandoverCaseSummaryDto
{
    public int HandoverId { get; set; }
    public int RequestId { get; set; }
    public int AssignmentId { get; set; }
    public int BeneficiaryId { get; set; }
    public string BeneficiaryName { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime? CompletedAt { get; set; }
}

public class ApproveHandoverRequestDto
{
    [MaxLength(2000)]
    public string? Comment { get; set; }

    [MaxLength(4000)]
    public string? SignatureData { get; set; }

    [MaxLength(1000)]
    public string? CertificateInfo { get; set; }
}

public class LegalDecisionCommentDto
{
    [Required(ErrorMessage = "Comment is required.")]
    [MinLength(3, ErrorMessage = "Comment must be at least 3 characters.")]
    [MaxLength(2000)]
    public string Comment { get; set; } = string.Empty;
}
