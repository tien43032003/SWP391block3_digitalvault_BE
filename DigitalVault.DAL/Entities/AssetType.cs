using System;
using System.Collections.Generic;

namespace DigitalVault.DAL.Entities;

public partial class AssetType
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

    public virtual ICollection<DigitalAsset> DigitalAssets { get; set; } = new List<DigitalAsset>();
}
