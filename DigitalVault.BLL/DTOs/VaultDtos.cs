using System.ComponentModel.DataAnnotations;

namespace DigitalVault.BLL.DTOs;

public class CreateVaultRequestDto
{
    [Required(ErrorMessage = "Tên kho không được để trống.")]
    [StringLength(100, ErrorMessage = "Tên kho tối đa 100 ký tự.")]
    public string VaultName { get; set; } = null!;

    [StringLength(500, ErrorMessage = "Mô tả tối đa 500 ký tự.")]
    public string? Description { get; set; }
}

public class UpdateVaultRequestDto
{
    [Required(ErrorMessage = "Tên kho không được để trống.")]
    [StringLength(100, ErrorMessage = "Tên kho tối đa 100 ký tự.")]
    public string VaultName { get; set; } = null!;

    [StringLength(500, ErrorMessage = "Mô tả tối đa 500 ký tự.")]
    public string? Description { get; set; }
}

public class VaultDto
{
    public int VaultId { get; set; }
    public int OwnerId { get; set; }
    public string VaultName { get; set; } = null!;
    public string? Description { get; set; }
    public string Status { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int AssetCount { get; set; }
    public int? AssignedExecutorId { get; set; }
    public string? AssignedExecutorName { get; set; }
}

public class VaultDetailDto : VaultDto
{
    public IReadOnlyList<DigitalAssetSummaryDto> Assets { get; set; } = [];
}
