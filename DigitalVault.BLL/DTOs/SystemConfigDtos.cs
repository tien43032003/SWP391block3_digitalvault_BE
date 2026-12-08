using System.ComponentModel.DataAnnotations;

namespace DigitalVault.BLL.DTOs;

public class SystemConfigDto
{
    public string ConfigKey { get; set; } = null!;
    public string ConfigValue { get; set; } = null!;
    public string ValueType { get; set; } = null!;
    public string Category { get; set; } = null!;
    public string? Description { get; set; }
    public int? UpdatedBy { get; set; }
    public string? UpdatedByName { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class UpsertSystemConfigRequestDto
{
    [Required(ErrorMessage = "ConfigValue không được để trống.")]
    [StringLength(1000, ErrorMessage = "ConfigValue tối đa 1000 ký tự.")]
    public string ConfigValue { get; set; } = null!;

    [StringLength(20)]
    public string ValueType { get; set; } = "String";

    [StringLength(50)]
    public string Category { get; set; } = "General";

    [StringLength(500)]
    public string? Description { get; set; }
}
