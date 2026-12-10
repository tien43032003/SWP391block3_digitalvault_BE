using System;

namespace DigitalVault.DAL.Entities;

public partial class UserSigningKey
{
    public int KeyId { get; set; }

    public int UserId { get; set; }

    public string PublicKeyPem { get; set; } = null!;

    public string Status { get; set; } = "Active";

    public DateTime CreatedAt { get; set; }

    public DateTime? RevokedAt { get; set; }

    public virtual User User { get; set; } = null!;
}
