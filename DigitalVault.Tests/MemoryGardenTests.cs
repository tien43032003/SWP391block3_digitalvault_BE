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

internal static class MemoryGardenTests
{
    public static async Task Run(Action<bool, string> check)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        connection.CreateFunction("sysdatetime", () => DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fffffff"));
        var options = new DbContextOptionsBuilder<DigitalVaultDbContext>().UseSqlite(connection).Options;

        var protection = new DocumentProtection(new SecurityOptions
        {
            EncryptionKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            RequireSignature = false
        });
        var store = new FakeStore();

        int ownerId, beneficiaryId, executorId;
        int vaultId;
        await using (var db = new DigitalVaultDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            await DbInitializer.SeedAsync(db, Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)));

            var now = DateTime.UtcNow;
            async Task<int> CreateUser(string email, string role)
            {
                var u = new User
                {
                    FullName = role + " User",
                    Email = email,
                    Status = "Active",
                    CreatedAt = now,
                    UpdatedAt = now
                };
                u.Roles.Add(await db.Roles.SingleAsync(r => r.RoleName == role));
                db.Users.Add(u);
                await db.SaveChangesAsync();
                return u.UserId;
            }

            ownerId = await CreateUser("garden-owner@example.test", "Owner");
            beneficiaryId = await CreateUser("garden-heir@example.test", "Beneficiary");
            executorId = await CreateUser("garden-exec@example.test", "Executor");
        }

        await using (var db = new DigitalVaultDbContext(options))
        {
            var vaults = new VaultService(new VaultRepository(db), store, protection, new FakeSender(), new ConfigurationBuilder().Build(), new WorkflowRepository(db));
            var vault = await vaults.CreateVault(ownerId, new CreateVaultInput { Name = "Vườn di sản" }, default);
            vaultId = vault.VaultId;
            var asset = await vaults.CreateAsset(ownerId, new CreateAssetInput { VaultId = vaultId, Name = "Kỷ vật", Type = "Memento" }, default);
            await vaults.AssignBeneficiary(ownerId, asset.AssetId, new AssignBeneficiaryInput { Email = "garden-heir@example.test", Relationship = "Child" }, default);
            await vaults.UploadOwnerDocument(ownerId, asset.AssetId, null, new UploadFile("memory.txt", "text/plain", "garden memory"u8.ToArray()), null, default);

            var mgmt = new ManagementService(new VaultRepository(db), new WorkflowRepository(db), store, protection);
            await mgmt.AssignExecutor(ownerId, vaultId, new ExecutorInput(executorId), default);
        }

        // 1. Check-in creates ProofOfLife + ConfirmAlive audit log, and OwnerAccountService formats it as Memory Garden
        await using (var db = new DigitalVaultDbContext(options))
        {
            var mgmt = new ManagementService(new VaultRepository(db), new WorkflowRepository(db), store, protection);
            var life = await mgmt.ConfirmAlive(ownerId, default);
            check(life.FrequencyDays == 30 && life.GracePeriodDays == 7 && life.TotalCheckIns == 1 && life.NextDueAt == life.LastConfirmedAliveAt!.Value.AddDays(30),
                "Memory Garden check-in returns full schedule and count");

            var logs = await new OwnerAccountService(new VaultRepository(db)).ActivityLogs(ownerId, default);
            check(logs.Any(l => l.Action == "Tưới cây trong Vườn ký ức"),
                "Owner activity log translates ConfirmAlive as Memory Garden watering");
        }

        // 2. Overdue past frequencyDays (30d) but within gracePeriodDays (7d) emits Warning with Memory Garden wording
        await using (var db = new DigitalVaultDbContext(options))
        {
            var proof = await db.ProofOfLives.SingleAsync(p => p.UserId == ownerId);
            var now = DateTime.UtcNow;
            proof.LastPingAt = now.AddDays(-32);
            proof.NextPingDue = proof.LastPingAt.AddDays(30);
            await db.SaveChangesAsync();

            var mgmt = new ManagementService(new VaultRepository(db), new WorkflowRepository(db), store, protection);
            var triggered = await mgmt.ProcessOverdueProofOfLives(now, default);
            check(triggered == 0, "overdue within grace period does not trigger DeadManSwitch");

            var warning = await db.Notifications.OrderByDescending(n => n.NotificationId).FirstAsync(n => n.UserId == ownerId && n.Type == "ProofOfLife");
            check(warning.Title.Contains("tưới cây trong Vườn ký ức") && warning.Message.Contains("tưới cây trong Vườn ký ức"),
                "overdue warning notification uses Memory Garden wording");
        }

        // 3. Overdue past frequencyDays + gracePeriodDays (37d) triggers DeadManSwitch with Memory Garden wording
        await using (var db = new DigitalVaultDbContext(options))
        {
            var proof = await db.ProofOfLives.SingleAsync(p => p.UserId == ownerId);
            var now = DateTime.UtcNow;
            proof.LastPingAt = now.AddDays(-39);
            proof.NextPingDue = proof.LastPingAt.AddDays(30);
            await db.SaveChangesAsync();

            var mgmt = new ManagementService(new VaultRepository(db), new WorkflowRepository(db), store, protection);
            var triggered = await mgmt.ProcessOverdueProofOfLives(now, default);
            check(triggered == 1, "overdue past grace period triggers DeadManSwitch handover");

            var triggeredNotice = await db.Notifications.OrderByDescending(n => n.NotificationId).FirstAsync(n => n.UserId == ownerId && n.Type == "ProofOfLife");
            check(triggeredNotice.Message.Contains("tưới cây trong Vườn ký ức"),
                "DeadManSwitch triggered notification uses Memory Garden wording");
        }
    }
}
