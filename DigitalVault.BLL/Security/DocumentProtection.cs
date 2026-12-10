using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using DigitalVault.BLL.DTOs;
using DigitalVault.DAL.Storage;

namespace DigitalVault.BLL.Security;

public sealed class SecurityOptions
{
    public string EncryptionKey { get; set; } = "";
    // Tắt tạm thời (Security:RequireSignature=false) để demo khi người dùng chưa có khóa ký
    public bool RequireSignature { get; set; } = true;
    public Dictionary<int, string> SignerCertificates { get; set; } = new();
    public List<string> TrustedRootCertificates { get; set; } = new();
}

public sealed record ProtectedDocument(
    UploadFile File,
    int SignerId,
    byte[]? Signature,
    string? Purpose = null,
    string? Sha256 = null,
    string? SignerPublicKey = null);

public sealed class DocumentProtection(SecurityOptions options)
{
    public async Task<ProtectedDocument> Read(IDocumentStore store, string path, CancellationToken ct)
    {
        try { return Decrypt(await store.Read(path, ct)); }
        catch (Exception ex) when (ex is CryptographicException or InvalidDataException or JsonException)
        { throw new WorkflowException(409, "Stored document failed integrity validation."); }
        catch (IOException) { throw new WorkflowException(503, "Stored document is unavailable. Retry after storage is restored."); }
    }

    public bool SignatureRequired => options.RequireSignature;

    // Không gửi chữ ký chỉ được chấp nhận khi công tắc tắt; đã gửi thì luôn phải đúng
    public bool Accepts(byte[] content, byte[]? signature, int signer) =>
        Accepts(content, signature, signer, null);

    public bool Accepts(byte[] content, byte[]? signature, int signer, string? signerPublicKey) =>
        signature is null ? !options.RequireSignature : Verify(content, signature, signer, signerPublicKey);

    public bool Verify(byte[] content, byte[]? signature, int signer) =>
        Verify(content, signature, signer, null);

    public bool Verify(byte[] content, byte[]? signature, int signer, string? signerPublicKey)
    {
        if (signature is null || signature.Length == 0 || content is null || content.Length == 0) return false;

        // Người đã có khóa riêng (hoặc giấy tờ lưu kèm khóa công khai): CHỈ chấp nhận chữ ký từ khóa đó
        if (!string.IsNullOrWhiteSpace(signerPublicKey))
        {
            return VerifyWithPublicKeyPem(content, signature, signerPublicKey);
        }

        // Người chưa có khóa riêng (hoặc giấy tờ cũ): kiểm tra theo chứng thư cấu hình sẵn
        return VerifyWithConfiguredCertificate(content, signature, signer);
    }

    public static bool VerifyWithPublicKeyPem(byte[] content, byte[]? signature, string? publicKeyPem)
    {
        if (signature is null || signature.Length == 0 || content is null || content.Length == 0 || string.IsNullOrWhiteSpace(publicKeyPem))
        {
            return false;
        }

        try
        {
            var normalized = publicKeyPem.Replace("\\n", "\n").Replace("\r\n", "\n").Trim();
            if (!PemEncoding.TryFind(normalized, out var fields)) return false;
            var label = normalized[fields.Label];
            if (label is not ("PUBLIC KEY" or "RSA PUBLIC KEY")) return false;

            using var rsa = RSA.Create();
            rsa.ImportFromPem(normalized);
            if (rsa.KeySize is < 2048 or > 4096) return false;

            return VerifyRsaSignature(rsa, content, signature);
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException or FormatException)
        {
            return false;
        }
    }

    private bool VerifyWithConfiguredCertificate(byte[] content, byte[] signature, int signer)
    {
        try
        {
            if (!options.SignerCertificates.TryGetValue(signer, out var rawPem) || string.IsNullOrWhiteSpace(rawPem))
            {
                rawPem = options.SignerCertificates.GetValueOrDefault(0)
                      ?? options.SignerCertificates.Values.FirstOrDefault();
            }
            if (string.IsNullOrEmpty(rawPem)) return false;

            var pem = rawPem.Replace("\\n", "\n");

            using var cert = X509Certificate2.CreateFromPem(pem);
            var now = DateTime.UtcNow;
            if (now < cert.NotBefore.ToUniversalTime() || now > cert.NotAfter.ToUniversalTime())
                return false;

            using var rsa = cert.GetRSAPublicKey();
            return rsa is not null && VerifyRsaSignature(rsa, content, signature);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static bool VerifyRsaSignature(RSA rsa, byte[] content, byte[] signature)
    {
        // Verify an toàn với chuẩn PKCS#1 v1.5
        if (rsa.VerifyData(content, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            return true;

        if (signature.Length == 256)
        {
            var marker = "%LV-EMBEDDED-SIG:"u8;
            var idx = content.AsSpan().LastIndexOf(marker);
            if (idx > 0)
            {
                var b64Text = System.Text.Encoding.ASCII.GetString(content.AsSpan(idx + marker.Length)).Trim();
                var embeddedSig = Convert.FromBase64String(b64Text);
                if (rsa.VerifyData(content.AsSpan(0, idx), embeddedSig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                    return true;
            }
        }
        return false;
    }

    private byte[] Key()
    {
        try { var key = Convert.FromBase64String(options.EncryptionKey); if (key.Length == 32) return key; } catch (FormatException) { }
        throw new WorkflowException(503, "Configure Security:EncryptionKey as a base64 32-byte secret.");
    }

    public static string ComputeSha256(byte[] content)
        => Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    public byte[] Encrypt(ProtectedDocument document)
    {
        var normalized = string.IsNullOrEmpty(document.Sha256)
            ? document with { Sha256 = ComputeSha256(document.File.Content) }
            : document;
        var plain = JsonSerializer.SerializeToUtf8Bytes(normalized);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16]; var cipher = new byte[plain.Length];
        using var aes = new AesGcm(Key(), 16);
        aes.Encrypt(nonce, plain, cipher, tag);
        return nonce.Concat(tag).Concat(cipher).ToArray();
    }

    public ProtectedDocument Decrypt(byte[] bytes)
    {
        if (bytes.Length < 28) throw new InvalidDataException("Invalid encrypted document.");
        var plain = new byte[bytes.Length - 28];
        using var aes = new AesGcm(Key(), 16);
        aes.Decrypt(bytes.AsSpan(0, 12), bytes.AsSpan(28), bytes.AsSpan(12, 16), plain);
        return JsonSerializer.Deserialize<ProtectedDocument>(plain) ?? throw new InvalidDataException();
    }
}
