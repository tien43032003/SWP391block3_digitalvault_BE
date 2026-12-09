using System.ComponentModel.DataAnnotations;

namespace DigitalVault.BLL.DTOs;

public class CreateDisputeRequestDto
{
    public int? HandoverId { get; set; }

    [Required(ErrorMessage = "Loại tranh chấp không được để trống.")]
    [StringLength(30)]
    public string DisputeType { get; set; } = "Other";

    [Required(ErrorMessage = "Lý do tranh chấp không được để trống.")]
    [MinLength(5, ErrorMessage = "Lý do tranh chấp tối thiểu 5 ký tự.")]
    [MaxLength(1000)]
    public string Reason { get; set; } = string.Empty;
}

public class CastDisputeVoteRequestDto
{
    [Required(ErrorMessage = "Quyết định biểu quyết không được để trống.")]
    [StringLength(20)]
    public string Decision { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Comment { get; set; }
}

public class ResolveDisputeRequestDto
{
    [Required]
    [StringLength(20)]
    public string ResolutionStatus { get; set; } = "Resolved";

    [Required(ErrorMessage = "Ghi chú phân giải không được để trống.")]
    [MinLength(3)]
    [MaxLength(1000)]
    public string ResolutionNote { get; set; } = string.Empty;

    /// <summary>
    /// Nếu true, các HandoverCase đang bị đóng băng do tranh chấp này sẽ bị hủy (Cancelled) thay vì mở lại (In_Progress).
    /// </summary>
    public bool CancelFrozenCases { get; set; }
}

public class DisputeVoteDto
{
    public int VoteId { get; set; }
    public int DisputeId { get; set; }
    public int VoterId { get; set; }
    public string VoterName { get; set; } = string.Empty;
    public string Decision { get; set; } = string.Empty;
    public string? Comment { get; set; }
    public DateTime VotedAt { get; set; }
}

public class DisputeCoOwnerDto
{
    public string FullName { get; set; } = string.Empty;
    public string RelationshipType { get; set; } = "Other";
    public int Tier { get; set; } = 4;
}

public class HandoverDisputeDto
{
    public int DisputeId { get; set; }
    public int RequestId { get; set; }
    public int? HandoverId { get; set; }
    public int RaisedBy { get; set; }
    public string RaisedByName { get; set; } = string.Empty;
    public string? RaisedByRelationship { get; set; }
    public int? RaisedByTier { get; set; }
    public string DisputeType { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? ResolutionNote { get; set; }
    public int? ResolvedBy { get; set; }
    public string? ResolvedByName { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime DueAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public List<DisputeCoOwnerDto> CoOwners { get; set; } = [];
    public List<DisputeVoteDto> Votes { get; set; } = [];
}
