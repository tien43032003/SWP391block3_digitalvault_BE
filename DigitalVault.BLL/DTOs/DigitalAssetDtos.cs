using System.ComponentModel.DataAnnotations;

namespace DigitalVault.BLL.DTOs;

public class CreateDigitalAssetRequestDto
{
    [Required(ErrorMessage = "Tên tài sản không được để trống.")]
    [StringLength(100, ErrorMessage = "Tên tài sản tối đa 100 ký tự.")]
    public string AssetName { get; set; } = null!;

    [Required(ErrorMessage = "Loại tài sản không được để trống.")]
    [StringLength(50, ErrorMessage = "Loại tài sản tối đa 50 ký tự.")]
    public string AssetType { get; set; } = null!;

    public string? Description { get; set; }
}

public class UpdateDigitalAssetRequestDto
{
    [Required(ErrorMessage = "Tên tài sản không được để trống.")]
    [StringLength(100, ErrorMessage = "Tên tài sản tối đa 100 ký tự.")]
    public string AssetName { get; set; } = null!;

    [Required(ErrorMessage = "Loại tài sản không được để trống.")]
    [StringLength(50, ErrorMessage = "Loại tài sản tối đa 50 ký tự.")]
    public string AssetType { get; set; } = null!;

    public string? Description { get; set; }
}

public class DigitalAssetSummaryDto
{
    public int AssetId { get; set; }
    public int VaultId { get; set; }
    public string AssetName { get; set; } = null!;
    public string AssetType { get; set; } = null!;
    public string? Description { get; set; }
    public string Status { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int ActiveBeneficiaryCount { get; set; }
    public int ActiveDocumentCount { get; set; }
}

public class DigitalAssetDetailDto : DigitalAssetSummaryDto
{
    public decimal TotalActiveAllocation { get; set; }
    public IReadOnlyList<BeneficiaryAssignmentDto> Beneficiaries { get; set; } = [];
    public IReadOnlyList<AssetDocumentDto> Documents { get; set; } = [];
}
