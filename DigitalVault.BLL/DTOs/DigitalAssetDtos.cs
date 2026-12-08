using System.ComponentModel.DataAnnotations;

namespace DigitalVault.BLL.DTOs;

public class CreateDigitalAssetRequestDto
{
    [Required(ErrorMessage = "Tên tài sản không được để trống.")]
    [StringLength(100, ErrorMessage = "Tên tài sản tối đa 100 ký tự.")]
    public string AssetName { get; set; } = null!;

    public int? AssetTypeId { get; set; }

    [StringLength(50, ErrorMessage = "Loại tài sản tối đa 50 ký tự.")]
    public string? AssetType { get; set; }

    public string? MetadataJson { get; set; }

    public string? Description { get; set; }
}

public class UpdateDigitalAssetRequestDto
{
    [Required(ErrorMessage = "Tên tài sản không được để trống.")]
    [StringLength(100, ErrorMessage = "Tên tài sản tối đa 100 ký tự.")]
    public string AssetName { get; set; } = null!;

    public int? AssetTypeId { get; set; }

    [StringLength(50, ErrorMessage = "Loại tài sản tối đa 50 ký tự.")]
    public string? AssetType { get; set; }

    public string? MetadataJson { get; set; }

    public string? Description { get; set; }
}

public class DigitalAssetSummaryDto
{
    public int AssetId { get; set; }
    public int VaultId { get; set; }
    public int? AssetTypeId { get; set; }
    public string? AssetTypeCode { get; set; }
    public string AssetName { get; set; } = null!;
    public string AssetType { get; set; } = null!;
    public string? MetadataJson { get; set; }
    public string? Description { get; set; }
    public string Status { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int ActiveBeneficiaryCount { get; set; }
    public int ActiveCoOwnerCount { get; set; }
    public int ActiveDocumentCount { get; set; }
}

public class DigitalAssetDetailDto : DigitalAssetSummaryDto
{
    public IReadOnlyList<BeneficiaryAssignmentDto> Beneficiaries { get; set; } = [];
    public IReadOnlyList<AssetCoOwnerDto> CoOwners { get; set; } = [];
    public IReadOnlyList<AssetDocumentDto> Documents { get; set; } = [];
}
