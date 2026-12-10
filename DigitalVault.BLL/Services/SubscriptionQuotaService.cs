using System.Collections.Concurrent;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Security;
using DigitalVault.DAL.Repositories;
using DigitalVault.DAL.Storage;

namespace DigitalVault.BLL.Services;

public sealed class SubscriptionQuotaOptions
{
    // Match the existing schema defaults for an Owner without a paid subscription.
    public int FreeMaxVaults { get; set; } = 1;
    public long FreeMaxStorageBytes { get; set; } = 1_073_741_824;
}

public sealed class SubscriptionQuotaService(
    IPaymentRepository payments,
    IVaultRepository vaults,
    IDocumentStore store,
    SubscriptionQuotaOptions options)
{
    private static readonly ConcurrentDictionary<int, SemaphoreSlim> UserLocks = new();

    public async Task<IDisposable> LockUser(int userId, CancellationToken ct)
    {
        var gate = UserLocks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        return new GateLease(gate);
    }

    public async Task EnsureCanCreateVault(int userId, CancellationToken ct)
    {
        var limits = await Limits(userId, ct);
        var activeCount = (await vaults.OwnerVaults(userId, ct)).Count(x => x.Status == "Active");
        if (activeCount >= limits.MaxVaults)
            throw new WorkflowException(409, $"Đã đạt giới hạn {limits.MaxVaults} kho. Hãy nâng gói hoặc đóng một kho đang hoạt động.");
    }

    public async Task EnsureStorageAvailable(int userId, long additionalBytes, CancellationToken ct)
    {
        var limits = await Limits(userId, ct);
        var paths = await payments.StorageDocumentPaths(userId, ct);
        long used = 0;
        foreach (var path in paths)
        {
            try { used = checked(used + await store.Length(path, ct)); }
            catch (OverflowException) { throw new WorkflowException(409, "Dung lượng đã lưu vượt phạm vi hạn mức được hỗ trợ."); }
            catch (IOException) { }
        }
        if (additionalBytes < 0 || used > limits.MaxStorageBytes - additionalBytes)
            throw new WorkflowException(409, $"Vượt giới hạn dung lượng. Đã dùng {used} byte, hạn mức là {limits.MaxStorageBytes} byte.");
    }

    private async Task<(int MaxVaults, long MaxStorageBytes)> Limits(int userId, CancellationToken ct)
    {
        var subscription = await payments.CurrentSubscription(userId, DateTime.UtcNow, ct);
        if (subscription is not null) return (subscription.Plan.MaxVaults, subscription.Plan.MaxStorageBytes);
        return (options.FreeMaxVaults, options.FreeMaxStorageBytes);
    }

    private sealed class GateLease(SemaphoreSlim gate) : IDisposable
    {
        private SemaphoreSlim? _gate = gate;
        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
    }
}
