using System.ComponentModel.DataAnnotations;

namespace DigitalVault.BLL.DTOs;

public class AssetTypeDto
{
    public int AssetTypeId { get; set; }
    public string TypeCode { get; set; } = null!;
    public string TypeName { get; set; } = null!;
    public string? Description { get; set; }
    public string AllowedExtensions { get; set; } = null!;
    public string AllowedMimeTypes { get; set; } = null!;
    public long? MaxFileSizeBytes { get; set; }
    public string? MetadataSchemaJson { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class CreateAssetTypeRequestDto
{
    [Required(ErrorMessage = "TypeCode không được để trống.")]
    [StringLength(50, ErrorMessage = "TypeCode tối đa 50 ký tự.")]
    public string TypeCode { get; set; } = null!;

    [Required(ErrorMessage = "TypeName không được để trống.")]
    [StringLength(100, ErrorMessage = "TypeName tối đa 100 ký tự.")]
    public string TypeName { get; set; } = null!;

    [StringLength(500)]
    public string? Description { get; set; }

    [Required(ErrorMessage = "AllowedExtensions không được để trống.")]
    [StringLength(500)]
    public string AllowedExtensions { get; set; } = null!;

    [Required(ErrorMessage = "AllowedMimeTypes không được để trống.")]
    [StringLength(500)]
    public string AllowedMimeTypes { get; set; } = null!;

    [Range(1, long.MaxValue, ErrorMessage = "MaxFileSizeBytes phải lớn hơn 0.")]
    public long? MaxFileSizeBytes { get; set; }

    public string? MetadataSchemaJson { get; set; }
}

public class UpdateAssetTypeRequestDto
{
    [Required(ErrorMessage = "TypeName không được để trống.")]
    [StringLength(100, ErrorMessage = "TypeName tối đa 100 ký tự.")]
    public string TypeName { get; set; } = null!;

    [StringLength(500)]
    public string? Description { get; set; }

    [Required(ErrorMessage = "AllowedExtensions không được để trống.")]
    [StringLength(500)]
    public string AllowedExtensions { get; set; } = null!;

    [Required(ErrorMessage = "AllowedMimeTypes không được để trống.")]
    [StringLength(500)]
    public string AllowedMimeTypes { get; set; } = null!;

    [Range(1, long.MaxValue, ErrorMessage = "MaxFileSizeBytes phải lớn hơn 0.")]
    public long? MaxFileSizeBytes { get; set; }

    public string? MetadataSchemaJson { get; set; }
}

public class SetAssetTypeStatusRequestDto
{
    public bool IsActive { get; set; }
}
