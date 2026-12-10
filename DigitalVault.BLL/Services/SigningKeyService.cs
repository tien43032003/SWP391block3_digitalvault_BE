using System.Security.Cryptography;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Security;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public sealed class SigningKeyService(ISigningKeyRepository repository, DocumentProtection? protection = null)
{
    private const int MinRsaKeyBits = 2048;
    private const int MaxRsaKeyBits = 4096;

    public async Task<SigningKeyDto?> GetCurrentAsync(int userId, CancellationToken ct)
    {
        var key = await repository.GetActiveByUserIdAsync(userId, ct);
        return key is null ? null : new SigningKeyDto(key.KeyId, key.PublicKeyPem, ToUtc(key.CreatedAt));
    }

    public async Task<SigningKeyDto> RegisterAsync(int userId, RegisterSigningKeyInput? input, CancellationToken ct)
    {
        var normalizedPem = ValidatePublicKeyPem(input?.PublicKeyPem);
        var saved = await repository.RegisterKeyAsync(userId, normalizedPem, DateTime.UtcNow, ct);
        return new SigningKeyDto(saved.KeyId, saved.PublicKeyPem, ToUtc(saved.CreatedAt));
    }

    public async Task<bool> VerifySignatureAsync(int userId, byte[] content, byte[]? signature, CancellationToken ct)
    {
        var key = await repository.GetActiveByUserIdAsync(userId, ct);
        if (protection is not null)
        {
            return protection.Verify(content, signature, userId, key?.PublicKeyPem);
        }

        return DocumentProtection.VerifyWithPublicKeyPem(content, signature, key?.PublicKeyPem);
    }

    public static string ValidatePublicKeyPem(string? rawPem)
    {
        if (string.IsNullOrWhiteSpace(rawPem))
        {
            throw new WorkflowException(400, "Vui lòng cung cấp khóa công khai RSA dạng PEM.");
        }

        var normalized = rawPem.Replace("\r\n", "\n").Trim();

        if (!PemEncoding.TryFind(normalized, out var pemFields))
        {
            throw new WorkflowException(400, "Khóa công khai không đúng định dạng PEM hợp lệ.");
        }

        if (pemFields.Location.Start.Value != 0 || pemFields.Location.End.Value != normalized.Length)
        {
            throw new WorkflowException(400, "Khóa công khai không đúng định dạng PEM hợp lệ.");
        }

        var label = normalized[pemFields.Label];
        if (label.Contains("PRIVATE", StringComparison.OrdinalIgnoreCase))
        {
            throw new WorkflowException(400, "Không được gửi khóa bí mật. Vui lòng chỉ gửi khóa công khai RSA.");
        }

        if (label is not ("PUBLIC KEY" or "RSA PUBLIC KEY"))
        {
            throw new WorkflowException(400, "Khóa gửi lên không phải là khóa công khai RSA hợp lệ.");
        }

        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(normalized);

            if (rsa.KeySize < MinRsaKeyBits || rsa.KeySize > MaxRsaKeyBits)
            {
                throw new WorkflowException(400, $"Độ dài khóa công khai RSA phải từ {MinRsaKeyBits} đến {MaxRsaKeyBits} bit.");
            }
        }
        catch (WorkflowException)
        {
            throw;
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException or FormatException)
        {
            throw new WorkflowException(400, "Khóa gửi lên không phải là khóa công khai RSA hợp lệ.");
        }

        return normalized;
    }

    private static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
