using System.ComponentModel.DataAnnotations;

namespace DigitalVault.BLL.DTOs;

public class CreateHandoverRequestDto
{
    [Range(1, int.MaxValue, ErrorMessage = "VaultId không hợp lệ.")]
    public int VaultId { get; set; }

    [StringLength(20, ErrorMessage = "RequestType tối đa 20 ký tự.")]
    public string RequestType { get; set; } = "Manual";

    public int? ExecutorId { get; set; }
}

public class HandoverCaseDto
{
    public int HandoverId { get; set; }
    public int AssignmentId { get; set; }
    public int AssetId { get; set; }
    public string AssetName { get; set; } = null!;
    public int BeneficiaryId { get; set; }
    public string BeneficiaryName { get; set; } = null!;
    public decimal Allocation { get; set; }
    public string Status { get; set; } = null!;
    public DateTime? CompletedAt { get; set; }
}

public class HandoverRequestDto
{
    public int RequestId { get; set; }
    public int VaultId { get; set; }
    public string VaultName { get; set; } = null!;
    public int ExecutorId { get; set; }
    public string ExecutorName { get; set; } = null!;
    public string? ExecutorSelectionMode { get; set; }
    public int? TriggeredByCheckId { get; set; }
    public string RequestType { get; set; } = null!;
    public string Status { get; set; } = null!;
    public DateTime InitiatedAt { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public IReadOnlyList<HandoverCaseDto> Cases { get; set; } = [];
}
