using System.Text.Json.Serialization;

namespace DigitalVault.BLL.DTOs;

public class SigningKeyDto
{
    public int KeyId { get; set; }
    public string PublicKeyPem { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? RevokedAt { get; set; }

    [JsonIgnore]
    public bool IsActive => Status == "Active";
}

public class CreateSigningKeyRequestDto
{
    public string PublicKeyPem { get; set; } = string.Empty;
}

public class SigningKeyResponseDto
{
    public int KeyId { get; set; }
    public string PublicKeyPem { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

public class SigningKeyValidationResult
{
    public bool IsValid { get; set; }
    public string? ErrorMessage { get; set; }
    public int KeySize { get; set; }
}