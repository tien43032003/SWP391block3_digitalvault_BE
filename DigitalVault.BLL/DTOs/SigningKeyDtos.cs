using System.ComponentModel.DataAnnotations;

namespace DigitalVault.BLL.DTOs;

public sealed record SigningKeyDto(int KeyId, string PublicKeyPem, DateTime CreatedAt);

public sealed class RegisterSigningKeyInput
{
    [Required(ErrorMessage = "Vui lòng cung cấp khóa công khai RSA.")]
    public string PublicKeyPem { get; set; } = string.Empty;
}
