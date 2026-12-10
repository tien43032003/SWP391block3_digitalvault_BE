using DigitalVault.DAL.Context;
using DigitalVault.DAL.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

// Kho tài liệu PostgreSQL khi database không với tới được: không cần database thật, chạy trong bộ test mặc định
static class DbDocumentStoreFailureTests
{
    public static async Task Run(Action<bool, string> check)
    {
        var services = new ServiceCollection();
        services.AddDbContext<DigitalVaultDbContext>(options =>
            options.UseNpgsql("Host=localhost;Port=1;Database=none;Username=x;Password=x;Timeout=2;Command Timeout=2"));
        await using var provider = services.BuildServiceProvider();
        var store = new DbDocumentStore(provider.GetRequiredService<IServiceScopeFactory>());

        // Lỗi phải thành IOException để BLL trả 503 "kho tài liệu tạm thời không dùng được" thay vì 500
        var read = false;
        try { await store.Read(Guid.NewGuid().ToString("N"), default); } catch (IOException) { read = true; }
        var write = false;
        try { await store.Write(new byte[] { 1 }, default); } catch (IOException) { write = true; }
        var length = false;
        try { await store.Length(Guid.NewGuid().ToString("N"), default); } catch (IOException) { length = true; }
        var delete = false;
        try { await store.Delete(Guid.NewGuid().ToString("N")); } catch (IOException) { delete = true; }

        check(read && write && length && delete, "postgres store reports an unreachable database as IOException for every operation");
    }
}
