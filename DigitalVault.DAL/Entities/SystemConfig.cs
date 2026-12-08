using System;

namespace DigitalVault.DAL.Entities;

public partial class SystemConfig
{
    public string ConfigKey { get; set; } = null!;

    public string ConfigValue { get; set; } = null!;

    public string ValueType { get; set; } = null!;

    public string Category { get; set; } = null!;

    public string? Description { get; set; }

    public int? UpdatedBy { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual User? UpdatedByNavigation { get; set; }
}
