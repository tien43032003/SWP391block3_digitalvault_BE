using System.Security.Cryptography;
using DigitalVault.BLL.Exceptions;
using Microsoft.Extensions.Configuration;

namespace DigitalVault.BLL.Services;

public class FileStorageService : IFileStorageService
{
    private const int IvSize = 16;
    private readonly string _rootPath;
    private readonly byte[]? _encryptionKey;

    public FileStorageService(IConfiguration configuration)
    {
        var configuredPath = configuration["FileStorage:RootPath"];
        _rootPath = Path.GetFullPath(string.IsNullOrWhiteSpace(configuredPath)
            ? Path.Combine(Directory.GetCurrentDirectory(), "App_Data", "Storage")
            : configuredPath);

        Directory.CreateDirectory(_rootPath);

        var keyBase64 = configuration["FileStorage:EncryptionKey"];
        if (!string.IsNullOrWhiteSpace(keyBase64))
        {
            var keyBytes = Convert.FromBase64String(keyBase64);
            if (keyBytes.Length != 32)
            {
                throw new InvalidOperationException("FileStorage:EncryptionKey must be a 32-byte (256-bit) base64 string.");
            }
            _encryptionKey = keyBytes;
        }
    }

    public async Task<string> SaveAsync(Stream content, string fileName, bool encrypt, CancellationToken cancellationToken = default)
    {
        var ext = Path.GetExtension(fileName);
        var safeExt = string.IsNullOrWhiteSpace(ext) ? ".bin" : ext.ToLowerInvariant();
        var relativeName = $"{Guid.NewGuid():N}{safeExt}";
        var fullPath = ResolveSafePath(relativeName);

        if (!encrypt)
        {
            await using var fileStream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            await content.CopyToAsync(fileStream, cancellationToken);
            return relativeName;
        }

        var key = RequireEncryptionKey();
        using var aes = Aes.Create();
        aes.KeySize = 256;
        aes.Key = key;
        aes.GenerateIV();

        await using var outStream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await outStream.WriteAsync(aes.IV.AsMemory(0, IvSize), cancellationToken);

        await using var cryptoStream = new CryptoStream(outStream, aes.CreateEncryptor(), CryptoStreamMode.Write);
        await content.CopyToAsync(cryptoStream, cancellationToken);
        await cryptoStream.FlushFinalBlockAsync(cancellationToken);

        return relativeName;
    }

    public async Task<Stream> OpenReadAsync(string storagePath, bool decrypt, CancellationToken cancellationToken = default)
    {
        var fullPath = ResolveSafePath(storagePath);
        if (!File.Exists(fullPath))
        {
            throw new NotFoundException("Stored document file could not be found.");
        }

        if (!decrypt)
        {
            return new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        }

        var key = RequireEncryptionKey();
        await using var fileStream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        if (fileStream.Length <= IvSize)
        {
            throw new BadRequestException("Encrypted document payload is invalid.");
        }

        var iv = new byte[IvSize];
        await fileStream.ReadExactlyAsync(iv.AsMemory(0, IvSize), cancellationToken);

        using var aes = Aes.Create();
        aes.KeySize = 256;
        aes.Key = key;
        aes.IV = iv;

        var memory = new MemoryStream();
        await using (var cryptoStream = new CryptoStream(fileStream, aes.CreateDecryptor(), CryptoStreamMode.Read))
        {
            await cryptoStream.CopyToAsync(memory, cancellationToken);
        }

        memory.Position = 0;
        return memory;
    }

    public Task DeleteIfExistsAsync(string storagePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(storagePath))
        {
            return Task.CompletedTask;
        }

        var fullPath = ResolveSafePath(storagePath);
        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }

        return Task.CompletedTask;
    }

    public string ResolveContentType(string fileName)
    {
        return Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".pdf" => "application/pdf",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".txt" => "text/plain",
            ".json" => "application/json",
            ".doc" => "application/msword",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            _ => "application/octet-stream"
        };
    }

    private string ResolveSafePath(string storagePath)
    {
        var candidate = Path.IsPathRooted(storagePath)
            ? Path.GetFullPath(storagePath)
            : Path.GetFullPath(Path.Combine(_rootPath, storagePath));

        if (!candidate.StartsWith(_rootPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(candidate, _rootPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException("Invalid storage path.");
        }

        return candidate;
    }

    private byte[] RequireEncryptionKey()
        => _encryptionKey ?? throw new InvalidOperationException(
            "Thiếu FileStorage:EncryptionKey trong User Secrets hoặc biến môi trường.");
}
