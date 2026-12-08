using System.Buffers.Binary;
using System.Security.Cryptography;
using DigitalVault.BLL.Interfaces;
using Microsoft.Extensions.Configuration;

namespace DigitalVault.BLL.Services;

public class AesEncryptionService : IEncryptionService
{
    private const int KeySizeBytes = 32; // AES-256
    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;
    private const int KeyIdHeaderBytes = 4;

    private readonly byte[] _masterKey;

    public AesEncryptionService(IConfiguration configuration)
    {
        var masterKeyBase64 = configuration["Encryption:MasterKey"];
        if (string.IsNullOrWhiteSpace(masterKeyBase64))
        {
            throw new InvalidOperationException(
                "Thiếu Encryption:MasterKey. Đặt chuỗi Base64 (32 bytes) bằng User Secrets hoặc biến môi trường.");
        }

        try
        {
            _masterKey = Convert.FromBase64String(masterKeyBase64);
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException("Encryption:MasterKey không đúng định dạng Base64.", ex);
        }

        if (_masterKey.Length != KeySizeBytes)
        {
            throw new InvalidOperationException("Encryption:MasterKey phải có độ dài chính xác 32 bytes (256-bit).");
        }
    }

    public string GenerateWrappedKey()
    {
        var dek = RandomNumberGenerator.GetBytes(KeySizeBytes);
        var wrappedPayload = EncryptGcm(dek, _masterKey);
        CryptographicOperations.ZeroMemory(dek);
        return Convert.ToBase64String(wrappedPayload);
    }

    public byte[] Encrypt(byte[] plaintext, string wrappedKeyBase64, int keyId)
    {
        var dek = UnwrapKey(wrappedKeyBase64);
        try
        {
            var cipherPayload = EncryptGcm(plaintext, dek);
            var result = new byte[KeyIdHeaderBytes + cipherPayload.Length];
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(0, KeyIdHeaderBytes), keyId);
            cipherPayload.CopyTo(result, KeyIdHeaderBytes);
            return result;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dek);
        }
    }

    public int ExtractKeyId(byte[] encryptedPayload)
    {
        if (encryptedPayload.Length < KeyIdHeaderBytes + NonceSizeBytes + TagSizeBytes)
        {
            throw new InvalidDataException("Dữ liệu mã hóa không hợp lệ hoặc bị hỏng.");
        }

        return BinaryPrimitives.ReadInt32LittleEndian(encryptedPayload.AsSpan(0, KeyIdHeaderBytes));
    }

    public byte[] Decrypt(byte[] encryptedPayload, string wrappedKeyBase64)
    {
        if (encryptedPayload.Length < KeyIdHeaderBytes + NonceSizeBytes + TagSizeBytes)
        {
            throw new InvalidDataException("Dữ liệu mã hóa không hợp lệ hoặc bị hỏng.");
        }

        var dek = UnwrapKey(wrappedKeyBase64);
        try
        {
            return DecryptGcm(encryptedPayload.AsSpan(KeyIdHeaderBytes), dek);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dek);
        }
    }

    private byte[] UnwrapKey(string wrappedKeyBase64)
    {
        var wrappedPayload = Convert.FromBase64String(wrappedKeyBase64);
        return DecryptGcm(wrappedPayload, _masterKey);
    }

    private static byte[] EncryptGcm(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> key)
    {
        var output = new byte[NonceSizeBytes + TagSizeBytes + plaintext.Length];
        var nonce = output.AsSpan(0, NonceSizeBytes);
        var tag = output.AsSpan(NonceSizeBytes, TagSizeBytes);
        var ciphertext = output.AsSpan(NonceSizeBytes + TagSizeBytes);

        RandomNumberGenerator.Fill(nonce);
        using var aesGcm = new AesGcm(key, TagSizeBytes);
        aesGcm.Encrypt(nonce, plaintext, ciphertext, tag);

        return output;
    }

    private static byte[] DecryptGcm(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> key)
    {
        if (payload.Length < NonceSizeBytes + TagSizeBytes)
        {
            throw new InvalidDataException("Payload mã hóa AES-GCM không hợp lệ.");
        }

        var nonce = payload[..NonceSizeBytes];
        var tag = payload.Slice(NonceSizeBytes, TagSizeBytes);
        var ciphertext = payload[(NonceSizeBytes + TagSizeBytes)..];

        var plaintext = new byte[ciphertext.Length];
        using var aesGcm = new AesGcm(key, TagSizeBytes);
        aesGcm.Decrypt(nonce, ciphertext, tag, plaintext);

        return plaintext;
    }
}
