using System.Security.Cryptography;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Security;
using DigitalVault.BLL.Services;
using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

// Công tắc Security:RequireSignature: tắt thì đi hết luồng bàn giao mà không cần chữ ký, mặc định vẫn bắt buộc
internal static class RequireSignatureTests
{
    public static async Task Run(Action<bool, string> check)
    {
        check(new SecurityOptions().RequireSignature, "signature is required by default");
        var bound = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Security:RequireSignature"] = "false" })
            .Build().GetSection("Security").Get<SecurityOptions>()!;
        check(!bound.RequireSignature, "Security:RequireSignature can be turned off by configuration");

        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        connection.CreateFunction("sysdatetime", () => DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fffffff"));
        var options = new DbContextOptionsBuilder<DigitalVaultDbContext>().UseSqlite(connection).Options;
        var protection = new DocumentProtection(new SecurityOptions
        {
            EncryptionKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            RequireSignature = false,
        });
        var store = new FakeStore();
        var file = new UploadFile("so-do.pdf", "application/pdf", "%PDF-1.4 ownership certificate"u8.ToArray());

        int owner, beneficiary, executor, verifier;
        await using (var db = new DigitalVaultDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            await DbInitializer.SeedAsync(db, Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)));
            async Task<int> Account(string email, string role)
            {
                var user = new User { FullName = role, Email = email, Status = "Active", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
                user.Roles.Add(await db.Roles.SingleAsync(r => r.RoleName == role));
                db.Users.Add(user);
                await db.SaveChangesAsync();
                return user.UserId;
            }
            owner = await Account("owner@example.test", "Owner");
            beneficiary = await Account("heir@example.test", "Beneficiary");
            executor = await Account("executor@example.test", "Executor");
            verifier = await Account("legal@example.test", "LegalVerifier");
        }

        // Mỗi thao tác dùng DbContext mới, giống mỗi request HTTP
        async Task<T> Vaults<T>(Func<VaultService, Task<T>> action)
        {
            await using var db = new DigitalVaultDbContext(options);
            return await action(new VaultService(new VaultRepository(db), store, protection, new FakeSender(), new ConfigurationBuilder().Build(), new WorkflowRepository(db)));
        }
        async Task<T> Management<T>(Func<ManagementService, Task<T>> action)
        {
            await using var db = new DigitalVaultDbContext(options);
            return await action(new ManagementService(new VaultRepository(db), new WorkflowRepository(db), store, protection));
        }

        var vault = await Vaults(s => s.CreateVault(owner, new CreateVaultInput { Name = "Kho" }, default));
        var asset = await Vaults(s => s.CreateAsset(owner, new CreateAssetInput { VaultId = vault.VaultId, Name = "Nhà", Type = "SafeCode" }, default));
        await Vaults(s => s.AssignBeneficiary(owner, asset.AssetId, new AssignBeneficiaryInput { Email = "heir@example.test", Allocation = 100 }, default));

        try
        {
            await Vaults(s => s.UploadOwnerDocument(owner, asset.AssetId, null, file, new byte[256], default));
            check(false, "a wrong signature is still rejected when signatures are optional");
        }
        catch (WorkflowException ex) { check(ex.StatusCode == 400, "a wrong signature is still rejected when signatures are optional"); }

        var uploaded = await Vaults(s => s.UploadOwnerDocument(owner, asset.AssetId, null, file, null, default));
        check(uploaded.SignatureValid is null, "owner uploads without a signature and it is not labelled as signed");

        await Management(async s => { await s.AssignExecutor(owner, vault.VaultId, new ExecutorInput(executor), default); return 0; });
        var request = await Management(s => s.CreateAssignedRequest(executor, vault.VaultId, default));
        await Vaults(s => s.UploadDeathCertificate(executor, request.RequestId, file, null, default));
        await Vaults(s => s.RequestLegal(executor, request.RequestId, verifier, "Nộp thẩm định", file, null, default));
        var review = await Management(s => s.Review(verifier, request.RequestId, "Approved", new ReviewInput("Hợp lệ"), file, null, default));
        check(review.Status == "Approved", "legal approval works with unsigned documents and an unsigned decision file");
        await using (var db = new DigitalVaultDbContext(options))
            check(await db.HandoverDocuments.CountAsync(d => d.UploadedBy == verifier) == 1, "unsigned legal decision file is stored");

        await Vaults(async s => { await s.StartHandover(executor, request.RequestId, default); return 0; });
        await Vaults(async s => { await s.Complete(executor, request.RequestId, file, null, default); return 0; });
        var cases = await Management(s => s.Cases(beneficiary, 1, 20, default));
        var receipt = await Management(s => s.ConfirmReceipt(beneficiary, cases.Items.Single().HandoverId, new ReceiptInput("Đã nhận"), file, null, default));
        check(receipt.Status == "Confirmed", "beneficiary confirms receipt without a signature");
    }
}
