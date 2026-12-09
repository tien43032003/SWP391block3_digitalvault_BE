using DigitalVault.BLL.DTOs;

namespace DigitalVault.BLL.Services;

public interface ISigningKeyService
{
    Task<SigningKeyResponseDto?> GetCurrentKeyAsync(CancellationToken cancellationToken = default);
    Task<SigningKeyResponseDto> RegisterKeyAsync(CreateSigningKeyRequestDto request, CancellationToken cancellationToken = default);
    Task<SigningKeyValidationResult> ValidatePublicKeyAsync(string publicKeyPem);
    Task<bool> VerifySignatureAsync(byte[] data, byte[] signature, int userId);
}