using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace DigitalVault.DAL.Entities;

[Table("USER_SIGNING_KEYS")]
public class UserSigningKey
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    [Column("KEY_ID")]
    public int KeyId { get; set; }

    [Column("USER_ID")]
    public int UserId { get; set; }

    [Required]
    [Column("PUBLIC_KEY_PEM", TypeName = "NVARCHAR(MAX)")]
    public string PublicKeyPem { get; set; } = string.Empty;

    [Required]
    [Column("STATUS", TypeName = "NVARCHAR(20)")]
    public string Status { get; set; } = "Active";

    [Column("CREATED_AT")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("REVOKED_AT")]
    public DateTime? RevokedAt { get; set; }

    // Navigation property
    [ForeignKey(nameof(UserId))]
    public virtual User? User { get; set; }

    // Helper properties
    [NotMapped]
    public bool IsActive => Status == "Active";
    
    [NotMapped]
    public bool IsRevoked => Status == "Revoked";

    public void Revoke()
    {
        Status = "Revoked";
        RevokedAt = DateTime.UtcNow;
    }
}

public static class SigningKeyStatus
{
    public const string Active = "Active";
    public const string Revoked = "Revoked";
}