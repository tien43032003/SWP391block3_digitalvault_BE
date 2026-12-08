using System.ComponentModel.DataAnnotations;

namespace DigitalVault.BLL.DTOs.Beneficiary;

public class BeneficiaryCaseSummaryDto
{
    public int HandoverId { get; set; }
    public int RequestId { get; set; }
    public string VaultName { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public int AssetId { get; set; }
    public string AssetName { get; set; } = string.Empty;
    public string AssetType { get; set; } = string.Empty;
    public decimal Allocation { get; set; }
    public string Status { get; set; } = string.Empty;
    public bool IsOtpVerified { get; set; }
    public bool IsReceiptConfirmed { get; set; }
    public DateTime? CompletedAt { get; set; }
}

public class OtpRequestResponseDto
{
    public int HandoverId { get; set; }
    public string Message { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
}

public class OtpVerifyRequestDto
{
    [Required(ErrorMessage = "OTP code is required.")]
    [StringLength(6, MinimumLength = 6, ErrorMessage = "OTP code must be 6 digits.")]
    public string OtpCode { get; set; } = string.Empty;
}

public class OtpVerifyResponseDto
{
    public int HandoverId { get; set; }
    public bool Verified { get; set; }
    public DateTime UnlockedUntilUtc { get; set; }
}

public class BeneficiaryInheritanceDto
{
    public int HandoverId { get; set; }
    public int RequestId { get; set; }
    public string VaultName { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public int AssetId { get; set; }
    public string AssetName { get; set; } = string.Empty;
    public string AssetType { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal Allocation { get; set; }
    public string Status { get; set; } = string.Empty;
    public bool IsReceiptConfirmed { get; set; }
    public List<AssetDocumentDto> Documents { get; set; } = [];
}

public class AssetDocumentDto
{
    public int DocumentId { get; set; }
    public int AssetId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string FileType { get; set; } = string.Empty;
    public string? FileHash { get; set; }
    public bool IsEncrypted { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime UploadedAt { get; set; }
}

public class ConfirmReceiptRequestDto
{
    [MaxLength(2000)]
    public string? ConfirmationNote { get; set; }
}

public class BeneficiaryReceiptDto
{
    public int ReceiptId { get; set; }
    public int HandoverId { get; set; }
    public int BeneficiaryId { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? ConfirmationNote { get; set; }
    public DateTime ConfirmedAt { get; set; }
}

public class DocumentIntegrityResultDto
{
    public int HandoverId { get; set; }
    public int DocumentId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string? StoredHash { get; set; }
    public string ComputedHash { get; set; } = string.Empty;
    public bool IsValid { get; set; }
    public DateTime VerifiedAtUtc { get; set; }
    public string Message { get; set; } = string.Empty;
}
