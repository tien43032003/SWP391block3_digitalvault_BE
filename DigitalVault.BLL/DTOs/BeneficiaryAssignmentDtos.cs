using System.ComponentModel.DataAnnotations;

namespace DigitalVault.BLL.DTOs;

public class CreateBeneficiaryAssignmentRequestDto
{
    [Range(1, int.MaxValue, ErrorMessage = "BeneficiaryId không hợp lệ.")]
    public int BeneficiaryId { get; set; }

    [Range(0.01, 100.00, ErrorMessage = "Tỷ lệ phân bổ phải lớn hơn 0 và không vượt quá 100%.")]
    public decimal Allocation { get; set; }
}

public class UpdateBeneficiaryAssignmentRequestDto
{
    [Range(0.01, 100.00, ErrorMessage = "Tỷ lệ phân bổ phải lớn hơn 0 và không vượt quá 100%.")]
    public decimal Allocation { get; set; }
}

public class BeneficiaryAssignmentDto
{
    public int AssignmentId { get; set; }
    public int AssetId { get; set; }
    public int BeneficiaryId { get; set; }
    public string BeneficiaryName { get; set; } = null!;
    public string BeneficiaryEmail { get; set; } = null!;
    public decimal Allocation { get; set; }
    public string Status { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class AssetBeneficiariesResponseDto
{
    public int AssetId { get; set; }
    public decimal TotalActiveAllocation { get; set; }
    public decimal RemainingAllocation { get; set; }
    public IReadOnlyList<BeneficiaryAssignmentDto> Assignments { get; set; } = [];
}
