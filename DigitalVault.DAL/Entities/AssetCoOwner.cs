using System;

namespace DigitalVault.DAL.Entities;

public partial class AssetCoOwner
{
    public int CoOwnerId { get; set; }

    public int AssetId { get; set; }

    public int UserId { get; set; }

    public string Role { get; set; } = null!;

    public string PermissionLevel { get; set; } = null!;

    public string Status { get; set; } = null!;

    public string? Note { get; set; }

    public int AddedBy { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual DigitalAsset Asset { get; set; } = null!;

    public virtual User User { get; set; } = null!;

    public virtual User AddedByNavigation { get; set; } = null!;
}
