using System.Text.RegularExpressions;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Security;
using DigitalVault.BLL.Services;
using DigitalVault.DAL.Context;
using DigitalVault.DAL.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

// Thông báo lỗi của luồng Owner và bàn giao phải là tiếng Việt để FE hiển thị đúng lý do
internal static class VietnameseErrorMessageTests
{
    public static async Task Run(Action<bool, string> check)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "DigitalVault.BLL"))) root = root.Parent;

        var english = new List<string>();
        foreach (var (file, pattern) in new[]
        {
            ("DigitalVault.BLL/Services/ManagementService.cs", "WorkflowException\\(\\d+, \\$?\"([^\"]*)\""),
            ("DigitalVault.BLL/Services/VaultService.cs", "WorkflowException\\(\\d+, \\$?\"([^\"]*)\""),
            ("DigitalVault.BLL/Services/SubscriptionQuotaService.cs", "WorkflowException\\(\\d+, \\$?\"([^\"]*)\""),
            ("DigitalVault.API/Authentication/FrontendSecurity.cs", "status = 409, detail = \"([^\"]*)\""),
        })
            english.AddRange(Regex.Matches(File.ReadAllText(Path.Combine(root!.FullName, file)), pattern)
                .Select(m => m.Groups[1].Value).Where(text => text.All(c => c < 128)).Select(text => $"{file}: {text}"));
        check(english.Count == 0, "owner and handover errors are Vietnamese" + (english.Count == 0 ? "" : $" ({english.Count} English):\n" + string.Join("\n", english)));

        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        connection.CreateFunction("sysdatetime", () => DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fffffff"));
        var options = new DbContextOptionsBuilder<DigitalVaultDbContext>().UseSqlite(connection).Options;
        await using var db = new DigitalVaultDbContext(options);
        await db.Database.EnsureCreatedAsync();
        await DbInitializer.SeedDefaultsAsync(db);
        var owner = (await new IdentityService(new VaultRepository(db)).Register(new RegisterInput { FullName = "Owner", Email = "owner@example.test", Password = "Registration123!", ConfirmPassword = "Registration123!" }, default)).UserId;
        var service = new VaultService(new VaultRepository(db), new FakeStore(), new DocumentProtection(new SecurityOptions()), new FakeSender(), new ConfigurationBuilder().Build(), new WorkflowRepository(db));
        var vault = await service.CreateVault(owner, new CreateVaultInput { Name = "Kho" }, default);

        async Task<string> Rejection()
        {
            try { await service.CreateHandoverRequest(owner, vault.VaultId, "Inheritance", default); return ""; }
            catch (WorkflowException ex) { return ex.Message; }
        }

        check((await Rejection()).Contains("chưa có tài sản"), "handover on an empty vault says there is no asset");
        await service.CreateAsset(owner, new CreateAssetInput { VaultId = vault.VaultId, Name = "Sổ tiết kiệm", Type = "SafeCode" }, default);
        var message = await Rejection();
        check(message.Contains("Sổ tiết kiệm") && message.Contains("thiếu giấy tờ") && message.Contains("chưa có người thụ hưởng"), "handover rejection names the asset and what it lacks");
    }
}
