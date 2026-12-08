using System;
using System.Collections.Generic;

namespace DigitalVault.DAL.Entities;

public partial class DigitalAsset
{
    public int AssetId { get; set; }

    public int VaultId { get; set; }

    public int? AssetTypeId { get; set; }

    public string AssetName { get; set; } = null!;

    public string AssetType { get; set; } = null!;

    public string? MetadataJson { get; set; }

    public string? Description { get; set; }

    public string Status { get; set; } = null!;

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual AssetType? AssetTypeNavigation { get; set; }

    public virtual ICollection<AssetCoOwner> AssetCoOwners { get; set; } = new List<AssetCoOwner>();

    public virtual ICollection<AssetDocument> AssetDocuments { get; set; } = new List<AssetDocument>();

    public virtual ICollection<BeneficiaryAssignment> BeneficiaryAssignments { get; set; } = new List<BeneficiaryAssignment>();

    public virtual ICollection<EncryptionKey> EncryptionKeys { get; set; } = new List<EncryptionKey>();

    public virtual Vault Vault { get; set; } = null!;
}
