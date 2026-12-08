using DigitalVault.BLL.Exceptions;
using DigitalVault.BLL.Interfaces;
using Microsoft.Extensions.Configuration;

namespace DigitalVault.BLL.Services;

public class LocalFileStorageService : DigitalVault.BLL.Interfaces.IFileStorageService
{
    private readonly string _rootPath;

    public LocalFileStorageService(IConfiguration configuration)
    {
        var configured = configuration["Storage:RootPath"];
        var basePath = string.IsNullOrWhiteSpace(configured) ? "AppStorage" : configured;
        _rootPath = Path.GetFullPath(basePath);
        Directory.CreateDirectory(_rootPath);
    }

    public async Task<string> SaveEncryptedFileAsync(
        int vaultId,
        int assetId,
        string originalFileName,
        byte[] encryptedData,
        CancellationToken cancellationToken = default)
    {
        var safeName = Path.GetFileName(originalFileName);
        if (string.IsNullOrWhiteSpace(safeName))
        {
            safeName = "document";
        }

        // Keep filename portion bounded so StoragePath always stays well below nvarchar(500)
        if (safeName.Length > 80)
        {
            var ext = Path.GetExtension(safeName);
            var nameOnly = Path.GetFileNameWithoutExtension(safeName);
            var maxBaseLen = Math.Max(1, 80 - ext.Length);
            safeName = nameOnly[..Math.Min(nameOnly.Length, maxBaseLen)] + ext;
        }

        var relativePath = Path.Combine(
            "documents",
            $"vault_{vaultId}",
            $"asset_{assetId}",
            $"{Guid.NewGuid():N}_{safeName}.enc");

        var fullPath = ResolveSafePath(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        await File.WriteAllBytesAsync(fullPath, encryptedData, cancellationToken);
        return relativePath.Replace('\\', '/');
    }

    public async Task<byte[]> ReadFileAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        var fullPath = ResolveSafePath(relativePath);
        if (!File.Exists(fullPath))
        {
            throw new NotFoundException("Không tìm thấy tệp tài liệu trên hệ thống lưu trữ.");
        }

        return await File.ReadAllBytesAsync(fullPath, cancellationToken);
    }

    public long GetTotalSize(IEnumerable<string> relativePaths)
    {
        long total = 0;
        foreach (var path in relativePaths)
        {
            var fullPath = ResolveSafePath(path);
            if (File.Exists(fullPath))
            {
                total += new FileInfo(fullPath).Length;
            }
        }
        return total;
    }

    private string ResolveSafePath(string relativePath)
    {
        var normalized = relativePath.Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.GetFullPath(Path.Combine(_rootPath, normalized));
        var rootWithSeparator = _rootPath.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
            ? _rootPath
            : _rootPath + Path.DirectorySeparatorChar;

        if (!fullPath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new BadRequestException("Đường dẫn tệp tin không hợp lệ.");
        }

        return fullPath;
    }
}
