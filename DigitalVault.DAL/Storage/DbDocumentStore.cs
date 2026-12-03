using System.Data.Common;
using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalVault.DAL.Storage;

// Kho tài liệu trong PostgreSQL. Là singleton nên mỗi thao tác tự tạo một scope để lấy DbContext riêng.
// Lỗi database được đổi thành IOException: BLL coi IOException là "kho tài liệu tạm thời không dùng được" (503)
public sealed class DbDocumentStore(IServiceScopeFactory scopes) : IDocumentStore
{
    private static string Validate(string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) throw new InvalidDataException("Invalid document identifier.");
        return id;
    }

    private static bool IsDatabaseFailure(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException) return true;
        }
        return false;
    }

    private async Task<T> InContext<T>(Func<DigitalVaultDbContext, Task<T>> action)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            return await action(scope.ServiceProvider.GetRequiredService<DigitalVaultDbContext>());
        }
        catch (Exception ex) when (IsDatabaseFailure(ex))
        {
            throw new IOException("Document storage is unavailable.", ex);
        }
    }

    public Task<string> Write(byte[] bytes, CancellationToken ct) => InContext(async db =>
    {
        var id = Guid.NewGuid().ToString("N");
        db.StoredDocuments.Add(new StoredDocument { DocumentId = id, Content = bytes, CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        return id;
    });

    public Task<byte[]> Read(string id, CancellationToken ct)
    {
        Validate(id);
        return InContext(async db =>
            await db.StoredDocuments.AsNoTracking().Where(x => x.DocumentId == id).Select(x => x.Content).SingleOrDefaultAsync(ct)
            ?? throw new FileNotFoundException("Document was not found.", id));
    }

    public Task<long> Length(string id, CancellationToken ct)
    {
        Validate(id);
        return InContext(async db =>
            await db.StoredDocuments.AsNoTracking().Where(x => x.DocumentId == id).Select(x => (long?)x.Content.Length).SingleOrDefaultAsync(ct) ?? 0L);
    }

    public Task Delete(string id)
    {
        Validate(id);
        return InContext(async db => await db.StoredDocuments.Where(x => x.DocumentId == id).ExecuteDeleteAsync());
    }
}
