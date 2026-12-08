namespace DigitalVault.BLL.Services;

public interface IFileStorageService
{
    Task<string> SaveAsync(Stream content, string fileName, bool encrypt, CancellationToken cancellationToken = default);
    Task<Stream> OpenReadAsync(string storagePath, bool decrypt, CancellationToken cancellationToken = default);
    Task DeleteIfExistsAsync(string storagePath, CancellationToken cancellationToken = default);
    string ResolveContentType(string fileName);
}
