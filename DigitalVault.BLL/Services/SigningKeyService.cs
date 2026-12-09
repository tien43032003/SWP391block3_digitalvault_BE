using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Exceptions;
using DigitalVault.BLL.Interfaces;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;
using Microsoft.Extensions.Logging;

namespace DigitalVault.BLL.Services;

public class SigningKeyService : ISigningKeyService
{
    private readonly ISigningKeyRepository _signingKeyRepository;
    private readonly ICurrentUserService _currentUserService;
    private readonly ILogger<SigningKeyService> _logger;

    public SigningKeyService(
        ISigningKeyRepository signingKeyRepository,
        ICurrentUserService currentUserService,
        ILogger<SigningKeyService> logger)
    {
        _signingKeyRepository = signingKeyRepository;
        _currentUserService = currentUserService;
        _logger = logger;
    }

    public async Task<SigningKeyResponseDto?> GetCurrentKeyAsync(CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.GetUserId();
        
        var activeKey = await _signingKeyRepository.GetActiveKeyByUserIdAsync(userId, cancellationToken);
        if (activeKey == null)
        {
            return null;
        }

        return new SigningKeyResponseDto
        {
            KeyId = activeKey.KeyId,
            PublicKeyPem = activeKey.PublicKeyPem,
            CreatedAt = activeKey.CreatedAt
        };
    }

    public async Task<SigningKeyResponseDto> RegisterKeyAsync(
        CreateSigningKeyRequestDto request, 
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.GetUserId();
        
        // Validate public key
        var validationResult = await ValidatePublicKeyAsync(request.PublicKeyPem);
        if (!validationResult.IsValid)
        {
            throw new BadRequestException(validationResult.ErrorMessage ?? "Khóa công khai không hợp lệ.");
        }

        // Check if user already has an active key
        var existingActiveKey = await _signingKeyRepository.GetActiveKeyByUserIdAsync(userId, cancellationToken);
        if (existingActiveKey != null)
        {
            // Revoke the existing active key
            existingActiveKey.Revoke();
            await _signingKeyRepository.UpdateKeyAsync(existingActiveKey, cancellationToken);
            
            _logger.LogInformation("Revoked existing signing key {KeyId} for user {UserId}", 
                existingActiveKey.KeyId, userId);
        }

        // Create new key
        var newKey = new UserSigningKey
        {
            UserId = userId,
            PublicKeyPem = request.PublicKeyPem.Trim(),
            Status = SigningKeyStatus.Active,
            CreatedAt = DateTime.UtcNow
        };

        var createdKey = await _signingKeyRepository.CreateKeyAsync(newKey, cancellationToken);
        
        _logger.LogInformation("Created new signing key {KeyId} for user {UserId} with {KeySize}-bit RSA", 
            createdKey.KeyId, userId, validationResult.KeySize);

        return new SigningKeyResponseDto
        {
            KeyId = createdKey.KeyId,
            PublicKeyPem = createdKey.PublicKeyPem,
            CreatedAt = createdKey.CreatedAt
        };
    }

    public async Task<SigningKeyValidationResult> ValidatePublicKeyAsync(string publicKeyPem)
    {
        var result = new SigningKeyValidationResult();
        
        if (string.IsNullOrWhiteSpace(publicKeyPem))
        {
            result.ErrorMessage = "Khóa công khai không được để trống.";
            return result;
        }

        // Check if it looks like a public key (not private key)
        var trimmedKey = publicKeyPem.Trim();
        if (trimmedKey.Contains("BEGIN PRIVATE KEY") || trimmedKey.Contains("BEGIN RSA PRIVATE KEY"))
        {
            result.ErrorMessage = "Đây là khóa bí mật. Vui lòng chỉ gửi khóa công khai.";
            return result;
        }

        if (!trimmedKey.Contains("BEGIN PUBLIC KEY") && !trimmedKey.Contains("BEGIN RSA PUBLIC KEY"))
        {
            result.ErrorMessage = "Khóa không đúng định dạng PEM. Vui lòng kiểm tra lại.";
            return result;
        }

        try
        {
            // Parse the public key
            using var rsa = RSA.Create();
            
            // Clean up the PEM format
            var pemLines = trimmedKey.Split('\n')
                .Where(line => !line.StartsWith("-----"))
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .ToArray();
                
            var pemBase64 = string.Join("", pemLines);
            var keyBytes = Convert.FromBase64String(pemBase64);
            
            rsa.ImportSubjectPublicKeyInfo(keyBytes, out _);
            
            // Check key size
            var keySize = rsa.KeySize;
            result.KeySize = keySize;
            
            if (keySize < 2048)
            {
                result.ErrorMessage = $"Khóa RSA phải có ít nhất 2048 bit (hiện tại: {keySize} bit).";
                return result;
            }
            
            if (keySize > 4096)
            {
                result.ErrorMessage = $"Khóa RSA không được vượt quá 4096 bit (hiện tại: {keySize} bit).";
                return result;
            }
            
            result.IsValid = true;
            return result;
        }
        catch (FormatException)
        {
            result.ErrorMessage = "Định dạng base64 của khóa không hợp lệ.";
            return result;
        }
        catch (CryptographicException ex)
        {
            result.ErrorMessage = $"Khóa không hợp lệ: {ex.Message}";
            return result;
        }
        catch (Exception ex)
        {
            result.ErrorMessage = $"Lỗi khi kiểm tra khóa: {ex.Message}";
            return result;
        }
    }

    public async Task<bool> VerifySignatureAsync(byte[] data, byte[] signature, int userId)
    {
        try
        {
            var activeKey = await _signingKeyRepository.GetActiveKeyByUserIdAsync(userId);
            if (activeKey == null)
            {
                return false;
            }

            using var rsa = RSA.Create();
            var pemLines = activeKey.PublicKeyPem.Trim().Split('\n')
                .Where(line => !line.StartsWith("-----"))
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .ToArray();
                
            var pemBase64 = string.Join("", pemLines);
            var keyBytes = Convert.FromBase64String(pemBase64);
            
            rsa.ImportSubjectPublicKeyInfo(keyBytes, out _);
            
            // Verify signature using SHA256 and PKCS#1 v1.5 padding
            return rsa.VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch
        {
            return false;
        }
    }
}