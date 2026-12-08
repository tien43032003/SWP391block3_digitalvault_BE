using System.ComponentModel.DataAnnotations;

namespace DigitalVault.BLL.DTOs;

public class ExecutorAssignmentDetailDto
{
    public int ExecutorAssignmentId { get; set; }
    public int VaultId { get; set; }
    public string VaultName { get; set; } = string.Empty;
    public int OwnerId { get; set; }
    public string OwnerName { get; set; } = string.Empty;
    public int ExecutorId { get; set; }
    public string ExecutorName { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public bool CanSubmitHandover { get; set; }
    public bool CanUploadDocuments { get; set; }
    public string FeeType { get; set; } = "None";
    public decimal FeeAmount { get; set; }
    public string? RewardNote { get; set; }
    public string RewardStatus { get; set; } = "Unpaid";
    public DateTime AssignedAt { get; set; }
    public DateTime? RespondedAt { get; set; }
}

public class DeclineExecutorAssignmentDto
{
    [MaxLength(500)]
    public string? Reason { get; set; }
}

public class UpdateExecutorAssignmentTermsDto
{
    public bool CanSubmitHandover { get; set; } = true;
    public bool CanUploadDocuments { get; set; } = true;

    [Required]
    [StringLength(20)]
    public string FeeType { get; set; } = "None";

    [Range(0, 999999999999.99)]
    public decimal FeeAmount { get; set; }

    [MaxLength(500)]
    public string? RewardNote { get; set; }
}

public class ExecutorBenefitDto
{
    public int ExecutorAssignmentId { get; set; }
    public int VaultId { get; set; }
    public string VaultName { get; set; } = string.Empty;
    public string AssignmentStatus { get; set; } = string.Empty;
    public string FeeType { get; set; } = "None";
    public decimal FeeAmount { get; set; }
    public string? RewardNote { get; set; }
    public string RewardStatus { get; set; } = "Unpaid";
}
