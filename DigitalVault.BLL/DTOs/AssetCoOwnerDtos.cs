using System.ComponentModel.DataAnnotations;

namespace DigitalVault.BLL.DTOs;

public class AssetCoOwnerDto
{
    public int CoOwnerId { get; set; }
    public int AssetId { get; set; }
    public int UserId { get; set; }
    public string UserName { get; set; } = null!;
    public string UserEmail { get; set; } = null!;
    public string Role { get; set; } = null!;
    public string PermissionLevel { get; set; } = null!;
    public string Status { get; set; } = null!;
    public string? Note { get; set; }
    public int AddedBy { get; set; }
    public string AddedByName { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class CreateAssetCoOwnerRequestDto
{
    [Range(1, int.MaxValue, ErrorMessage = "UserId không hợp lệ.")]
    public int UserId { get; set; }

    [StringLength(30)]
    public string Role { get; set; } = "CoOwner";

    [StringLength(30)]
    public string PermissionLevel { get; set; } = "Read";

    [StringLength(500)]
    public string? Note { get; set; }
}

public class UpdateAssetCoOwnerRequestDto
{
    [Required(ErrorMessage = "Role không được để trống.")]
    [StringLength(30)]
    public string Role { get; set; } = "CoOwner";

    [Required(ErrorMessage = "PermissionLevel không được để trống.")]
    [StringLength(30)]
    public string PermissionLevel { get; set; } = "Read";

    [StringLength(500)]
    public string? Note { get; set; }
}
