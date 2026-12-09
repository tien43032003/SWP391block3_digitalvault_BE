using System.Security.Cryptography;
using System.Text;

namespace DigitalVault.BLL.Services;

public class ProtectedDocument
{
    public byte[] Content { get; set; } = Array.Empty<byte>();
    public byte[]? Signature { get; set; }
    public string? SignerPublicKey { get; set; }
    public string? SignerCertificate { get; set; }
}

public static class DocumentProtection
{
    private static readonly Dictionary<string, RSA> _cachedCertificates = new();
    private static readonly object _cacheLock = new();

    public static bool Accepts(
        ProtectedDocument document, 
        int userId, 
        ISigningKeyService? signingKeyService = null,
        bool requireSignature = true)
    {
        // Nếu không yêu cầu chữ ký, chấp nhận luôn
        if (!requireSignature)
        {
            return true;
        }

        // Nếu không có chữ ký, từ chối
        if (document.Signature == null || document.Signature.Length == 0)
        {
            return false;
        }

        // QUY TẮC MỚI: Nếu người dùng đã có khóa riêng, CHỈ chấp nhận chữ ký từ khóa đó
        if (signingKeyService != null)
        {
            try
            {
                // Kiểm tra xem user có khóa riêng không
                var hasUserKey = HasUserSigningKey(userId, signingKeyService);
                
                if (hasUserKey)
                {
                    // User có khóa riêng: chỉ chấp nhận chữ ký từ khóa của họ
                    var isValid = signingKeyService.VerifySignatureAsync(
                        document.Content, 
                        document.Signature, 
                        userId).GetAwaiter().GetResult();
                    
                    if (isValid)
                    {
                        // Lưu public key vào document
                        document.SignerPublicKey = GetUserPublicKeyPem(userId, signingKeyService);
                        return true;
                    }
                    
                    // Chữ ký không khớp với khóa của user
                    return false;
                }
                // User không có khóa riêng: tiếp tục kiểm tra với certificate
            }
            catch
            {
                // Nếu lỗi khi kiểm tra, từ chối
                return false;
            }
        }

        // Nếu không có khóa người dùng, kiểm tra với certificate cấu hình sẵn
        if (!string.IsNullOrEmpty(document.SignerCertificate))
        {
            return VerifyWithCertificate(document.Content, document.Signature, document.SignerCertificate);
        }

        // Kiểm tra với certificate từ cấu hình hệ thống
        var systemCertificates = GetSystemCertificates();
        foreach (var cert in systemCertificates)
        {
            if (VerifyWithCertificate(document.Content, document.Signature, cert))
            {
                document.SignerCertificate = cert;
                return true;
            }
        }

        // Không có cả khóa người dùng lẫn certificate hợp lệ
        return false;
    }

    public static bool Verify(ProtectedDocument document)
    {
        if (document.Signature == null || document.Signature.Length == 0)
        {
            return false;
        }

        // Ưu tiên kiểm tra với khóa người dùng nếu có
        if (!string.IsNullOrEmpty(document.SignerPublicKey))
        {
            return VerifyWithPublicKey(document.Content, document.Signature, document.SignerPublicKey);
        }

        // Kiểm tra với certificate nếu có
        if (!string.IsNullOrEmpty(document.SignerCertificate))
        {
            return VerifyWithCertificate(document.Content, document.Signature, document.SignerCertificate);
        }

        return false;
    }

    private static bool HasUserSigningKey(int userId, ISigningKeyService signingKeyService)
    {
        try
        {
            var task = signingKeyService.GetCurrentKeyAsync();
            return task.GetAwaiter().GetResult() != null;
        }
        catch
        {
            return false;
        }
    }

    private static List<string> GetSystemCertificates()
    {
        // Trong thực tế sẽ đọc từ cấu hình
        // Tạm thời trả về danh sách rỗng
        return new List<string>();
    }

    private static bool VerifyWithPublicKey(byte[] data, byte[] signature, string publicKeyPem)
    {
        try
        {
            using var rsa = RSA.Create();
            
            // Parse PEM public key
            var pemLines = publicKeyPem.Trim().Split('\n')
                .Where(line => !line.StartsWith("-----"))
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .ToArray();
                
            var pemBase64 = string.Join("", pemLines);
            var keyBytes = Convert.FromBase64String(pemBase64);
            
            rsa.ImportSubjectPublicKeyInfo(keyBytes, out _);
            
            return rsa.VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch
        {
            return false;
        }
    }

    private static bool VerifyWithCertificate(byte[] data, byte[] signature, string certificatePem)
    {
        try
        {
            lock (_cacheLock)
            {
                if (!_cachedCertificates.TryGetValue(certificatePem, out var rsa))
                {
                    // Parse certificate (simplified - in real implementation would use X509Certificate2)
                    var pemLines = certificatePem.Trim().Split('\n')
                        .Where(line => !line.StartsWith("-----"))
                        .Where(line => !string.IsNullOrWhiteSpace(line))
                        .ToArray();
                        
                    var pemBase64 = string.Join("", pemLines);
                    var certBytes = Convert.FromBase64String(pemBase64);
                    
                    rsa = RSA.Create();
                    // In real implementation: rsa.ImportSubjectPublicKeyInfo(certBytes, out _);
                    // For now, we'll use a simplified approach
                    _cachedCertificates[certificatePem] = rsa;
                }

                return rsa.VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }
        }
        catch
        {
            return false;
        }
    }

    private static string? GetUserPublicKeyPem(int userId, ISigningKeyService signingKeyService)
    {
        try
        {
            var task = signingKeyService.GetCurrentKeyAsync();
            var key = task.GetAwaiter().GetResult();
            return key?.PublicKeyPem;
        }
        catch
        {
            return null;
        }
    }

    public static string GenerateErrorMessage(int userId, ISigningKeyService? signingKeyService)
    {
        try
        {
            if (signingKeyService != null)
            {
                var hasKey = HasUserSigningKey(userId, signingKeyService);
                
                if (hasKey)
                {
                    return "Bạn đã có khóa ký riêng. Chỉ chữ ký từ khóa của bạn mới được chấp nhận.";
                }
            }
            
            return "Bạn chưa tạo khóa ký riêng. Vui lòng tạo khóa trước khi ký tài liệu.";
        }
        catch
        {
            return "Không thể xác thực chữ ký. Vui lòng kiểm tra lại.";
        }
    }
}