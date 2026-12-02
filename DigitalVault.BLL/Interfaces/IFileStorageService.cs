namespace DigitalVault.BLL.Interfaces;

public interface IFileStorageService
{
    Task<string> SaveEncryptedFileAsync(int vaultId, int assetId, string originalFileName, byte[] encryptedData, CancellationToken cancellationToken = default);
    Task<byte[]> ReadFileAsync(string relativePath, CancellationToken cancellationToken = default);
    long GetTotalSize(IEnumerable<string> relativePaths);
}
