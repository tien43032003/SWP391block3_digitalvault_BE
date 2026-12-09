using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using DigitalVault.API.Authentication;
using DigitalVault.API.Controllers;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Security;
using DigitalVault.BLL.Services;
using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;
using DigitalVault.DAL.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

internal static class SystemSettingsTests
{
    public static async Task Run(Action<bool, string> check)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        connection.CreateFunction("sysdatetime", () => DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fffffff"));
        var dbOptions = new DbContextOptionsBuilder<DigitalVaultDbContext>().UseSqlite(connection).Options;

        using var rsa = RSA.Create(2048);
        var certReq = new CertificateRequest("CN=SystemSettings test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        certReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        certReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyCertSign, true));
        using var cert = certReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        var security = new SecurityOptions
        {
            EncryptionKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            RequireSignature = false,
            TrustedRootCertificates = new() { cert.ExportCertificatePem() }
        };

        var sender = new FakeSender();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        TestAuthentication.Configure(builder.Configuration);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64))
        });
        builder.Services.AddControllers().AddApplicationPart(typeof(AdminController).Assembly);
        builder.Services.AddDbContext<DigitalVaultDbContext>(o => o.UseSqlite(connection));
        builder.Services.AddScoped<IVaultRepository, VaultRepository>();
        builder.Services.AddScoped<IWorkflowRepository, WorkflowRepository>();
        builder.Services.AddScoped<ISystemSettingsService, SystemSettingsService>();
        builder.Services.AddScoped<IdentityService>();
        builder.Services.AddScoped<VaultService>();
        builder.Services.AddScoped<ManagementService>();
        builder.Services.AddScoped<AdminService>();
        builder.Services.AddScoped<OwnerAccountService>();
        builder.Services.AddScoped<IBeneficiaryService, BeneficiaryService>();
        builder.Services.AddSingleton(security);
        builder.Services.AddSingleton<DocumentProtection>();
        builder.Services.AddSingleton<IDocumentStore, FakeStore>();
        builder.Services.AddSingleton<IOtpSender>(sender);
        builder.Services.AddSingleton<OtpService>();
        builder.Services.AddVaultJwt(builder.Configuration);
        builder.Services.AddAuthorization();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddRateLimiter(o =>
        {
            foreach (var policy in new[] { "login", "otp" })
                o.AddPolicy(policy, _ => System.Threading.RateLimiting.RateLimitPartition.GetNoLimiter("test"));
        });

        await using var app = builder.Build();
        app.UseVaultErrors();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.MapControllers();

        var ids = new Dictionary<string, int>();
        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            await db.Database.EnsureCreatedAsync();
            await DbInitializer.SeedAsync(db, "TestAdminPass123!");
            var hash = IdentityService.HashPassword("Registration123!");
            foreach (var (name, role) in new[]
            {
                ("owner", "Owner"),
                ("recipient", "Beneficiary"),
                ("executor", "Executor"),
                ("legal", "LegalVerifier")
            })
            {
                var u = new User
                {
                    FullName = name,
                    Email = name + "@example.test",
                    Status = "Active",
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                u.Roles.Add(await db.Roles.SingleAsync(r => r.RoleName == role));
                u.Authentications.Add(new Authentication
                {
                    PasswordHash = hash,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                });
                db.Users.Add(u);
            }
            await db.SaveChangesAsync();
            foreach (var u in await db.Users.ToListAsync()) ids[u.FullName] = u.UserId;
            ids["admin"] = ids["System Administrator"];
        }

        await app.StartAsync();
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://localhost");
        var issuer = app.Services.GetRequiredService<IAccessTokenIssuer>();
        void As(string name) => client.DefaultRequestHeaders.Authorization = new("Bearer", issuer.Issue(new(ids[name], Array.Empty<string>())).AccessToken);

        // 1. Auth & Role enforcement for /api/admin/settings
        check((await client.GetAsync("/api/admin/settings")).StatusCode == HttpStatusCode.Unauthorized,
            "GET /api/admin/settings requires authentication");

        As("owner");
        check((await client.GetAsync("/api/admin/settings")).StatusCode == HttpStatusCode.Forbidden,
            "GET /api/admin/settings rejects non-admin");
        check((await client.PutAsJsonAsync("/api/admin/settings", new { items = new[] { new { key = "upload.maxFileSizeMb", value = "5" } } })).StatusCode == HttpStatusCode.Forbidden,
            "PUT /api/admin/settings rejects non-admin");

        // 2. Admin GET returns all 5 default settings
        As("admin");
        var initial = (await client.GetFromJsonAsync<List<SystemSettingDto>>("/api/admin/settings"))!;
        check(initial.Count == 5 &&
              initial.Any(s => s.Key == SystemSettingKeys.ProofOfLifeFrequencyDays && s.Value == "30") &&
              initial.Any(s => s.Key == SystemSettingKeys.ProofOfLifeGracePeriodDays && s.Value == "7") &&
              initial.Any(s => s.Key == SystemSettingKeys.UploadMaxFileSizeMb && s.Value == "10") &&
              initial.Any(s => s.Key == SystemSettingKeys.OtpExpiryMinutes && s.Value == "5") &&
              initial.Any(s => s.Key == SystemSettingKeys.DisputeReviewDays && s.Value == "7") &&
              initial.All(s => !string.IsNullOrWhiteSpace(s.Description) && s.UpdatedAt.Kind == DateTimeKind.Utc),
            "GET /api/admin/settings returns all 5 seeded settings with description and UTC updatedAt");

        // 3. Validation failures on PUT /api/admin/settings
        check((await client.PutAsJsonAsync("/api/admin/settings", new { items = Array.Empty<object>() })).StatusCode == HttpStatusCode.BadRequest,
            "PUT /api/admin/settings rejects empty items");
        check((await client.PutAsJsonAsync("/api/admin/settings", new { items = new[] { new { key = "unknown.key", value = "5" } } })).StatusCode == HttpStatusCode.BadRequest,
            "PUT /api/admin/settings rejects unknown key");
        check((await client.PutAsJsonAsync("/api/admin/settings", new
        {
            items = new[]
            {
                new { key = "upload.maxFileSizeMb", value = "5" },
                new { key = "upload.maxFileSizeMb", value = "6" }
            }
        })).StatusCode == HttpStatusCode.BadRequest,
            "PUT /api/admin/settings rejects duplicate keys");

        foreach (var (key, badVal) in new[]
        {
            (SystemSettingKeys.UploadMaxFileSizeMb, "abc"),
            (SystemSettingKeys.UploadMaxFileSizeMb, "0"),
            (SystemSettingKeys.UploadMaxFileSizeMb, "-1"),
            (SystemSettingKeys.UploadMaxFileSizeMb, "11"),
            (SystemSettingKeys.ProofOfLifeFrequencyDays, "0"),
            (SystemSettingKeys.ProofOfLifeFrequencyDays, "366"),
            (SystemSettingKeys.ProofOfLifeGracePeriodDays, "0"),
            (SystemSettingKeys.ProofOfLifeGracePeriodDays, "91"),
            (SystemSettingKeys.OtpExpiryMinutes, "0"),
            (SystemSettingKeys.OtpExpiryMinutes, "61"),
            (SystemSettingKeys.DisputeReviewDays, "0"),
            (SystemSettingKeys.DisputeReviewDays, "91")
        })
        {
            var badRes = await client.PutAsJsonAsync("/api/admin/settings", new { items = new[] { new { key, value = badVal } } });
            check(badRes.StatusCode == HttpStatusCode.BadRequest, $"PUT /api/admin/settings rejects {key}={badVal}");
        }

        // 4. Valid update & AuditLog persistence
        var updateRes = await client.PutAsJsonAsync("/api/admin/settings", new
        {
            items = new[]
            {
                new { key = SystemSettingKeys.UploadMaxFileSizeMb, value = "1" },
                new { key = SystemSettingKeys.ProofOfLifeFrequencyDays, value = "15" },
                new { key = SystemSettingKeys.ProofOfLifeGracePeriodDays, value = "3" },
                new { key = SystemSettingKeys.OtpExpiryMinutes, value = "12" },
                new { key = SystemSettingKeys.DisputeReviewDays, value = "14" }
            }
        });
        check(updateRes.StatusCode == HttpStatusCode.OK, "PUT /api/admin/settings updates valid bounded settings");
        var updated = (await updateRes.Content.ReadFromJsonAsync<List<SystemSettingDto>>())!;
        check(updated.Single(s => s.Key == SystemSettingKeys.UploadMaxFileSizeMb).Value == "1" &&
              updated.Single(s => s.Key == SystemSettingKeys.ProofOfLifeFrequencyDays).Value == "15" &&
              updated.Single(s => s.Key == SystemSettingKeys.ProofOfLifeGracePeriodDays).Value == "3" &&
              updated.Single(s => s.Key == SystemSettingKeys.OtpExpiryMinutes).Value == "12" &&
              updated.Single(s => s.Key == SystemSettingKeys.DisputeReviewDays).Value == "14",
            "PUT /api/admin/settings returns updated setting values");

        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            check(await db.AuditLogs.CountAsync(a => a.Action == "UpdateSystemSettings" && a.EntityType == "SystemSetting" && a.UserId == ids["admin"]) == 1,
                "PUT /api/admin/settings writes UpdateSystemSettings audit log entry on change");
        }

        // 5. Enforce upload.maxFileSizeMb = 1 across controller, VaultService, and ManagementService
        As("owner");
        var vault = (await (await client.PostAsJsonAsync("/api/owner/vaults", new { name = "Settings Vault" })).Content.ReadFromJsonAsync<VaultDto>())!;
        var asset = (await (await client.PostAsJsonAsync("/api/owner/assets", new { vaultId = vault.VaultId, name = "Settings Asset", type = "SafeCode" })).Content.ReadFromJsonAsync<AssetDto>())!;
        await client.PostAsJsonAsync($"/api/owner/assets/{asset.AssetId}/beneficiaries", new { email = "recipient@example.test", relationship = "Child" });

        var overLimitBytes = new byte[1 * 1024 * 1024 + 1];
        overLimitBytes[0] = (byte)'%'; overLimitBytes[1] = (byte)'P'; overLimitBytes[2] = (byte)'D'; overLimitBytes[3] = (byte)'F';
        using (var overForm = new MultipartFormDataContent())
        {
            var file = new ByteArrayContent(overLimitBytes);
            file.Headers.ContentType = new("application/pdf");
            overForm.Add(file, "File", "too-big.pdf");
            var overRes = await client.PostAsync($"/api/owner/assets/{asset.AssetId}/documents", overForm);
            check(overRes.StatusCode == HttpStatusCode.RequestEntityTooLarge,
                "VaultController enforces dynamic upload.maxFileSizeMb = 1 MB with 413");
        }

        using (var okForm = new MultipartFormDataContent())
        {
            var smallBytes = "%PDF-1.4 small ok"u8.ToArray();
            var file = new ByteArrayContent(smallBytes);
            file.Headers.ContentType = new("application/pdf");
            okForm.Add(file, "File", "small.pdf");
            var okRes = await client.PostAsync($"/api/owner/assets/{asset.AssetId}/documents", okForm);
            check(okRes.StatusCode == HttpStatusCode.OK, "upload <= configured upload.maxFileSizeMb succeeds");
        }

        var tooLargeFile = new UploadFile("too-big.pdf", "application/pdf", overLimitBytes);
        var okFile = new UploadFile("ok.pdf", "application/pdf", "%PDF-1.4 ok"u8.ToArray());

        async Task<T> WithServices<T>(Func<VaultService, ManagementService, Task<T>> action)
        {
            await using var scope = app.Services.CreateAsyncScope();
            return await action(
                scope.ServiceProvider.GetRequiredService<VaultService>(),
                scope.ServiceProvider.GetRequiredService<ManagementService>());
        }

        var vault413 = false;
        try { await WithServices((vaultService, _) => vaultService.UploadOwnerDocument(ids["owner"], asset.AssetId, null, tooLargeFile, null, default)); }
        catch (WorkflowException ex) when (ex.StatusCode == 413) { vault413 = true; }
        check(vault413, "VaultService enforces dynamic upload.maxFileSizeMb = 1 MB with 413");

        await client.PutAsJsonAsync($"/api/owner/vaults/{vault.VaultId}/executor", new { executorId = ids["executor"] });
        var handover = (await (await client.PostAsJsonAsync($"/api/owner/vaults/{vault.VaultId}/handovers", new { })).Content.ReadFromJsonAsync<HandoverDto>())!;
        await WithServices((_, mgmtService) => mgmtService.AcceptRequest(ids["executor"], handover.RequestId, default));
        await WithServices((vaultService, _) => vaultService.UploadDeathCertificate(ids["executor"], handover.RequestId, okFile, null, default));
        await WithServices((vaultService, _) => vaultService.RequestLegal(ids["executor"], handover.RequestId, ids["legal"], "Evidence", okFile, null, default));

        var review413 = false;
        try { await WithServices((_, mgmtService) => mgmtService.Review(ids["legal"], handover.RequestId, "Approved", new("OK"), tooLargeFile, null, default)); }
        catch (WorkflowException ex) when (ex.StatusCode == 413) { review413 = true; }
        check(review413, "ManagementService.Review enforces dynamic upload.maxFileSizeMb = 1 MB with 413");

        await WithServices((_, mgmtService) => mgmtService.Review(ids["legal"], handover.RequestId, "Approved", new("OK"), okFile, null, default));
        await WithServices(async (vaultService, _) => { await vaultService.StartHandover(ids["executor"], handover.RequestId, default); return 0; });
        await WithServices(async (vaultService, _) => { await vaultService.Complete(ids["executor"], handover.RequestId, okFile, null, default); return 0; });

        var caseId = (await WithServices((_, mgmtService) => mgmtService.Cases(ids["recipient"], 1, 20, default))).Items.Single().HandoverId;
        var receipt413 = false;
        try { await WithServices((_, mgmtService) => mgmtService.ConfirmReceipt(ids["recipient"], caseId, new("Received"), tooLargeFile, null, default)); }
        catch (WorkflowException ex) when (ex.StatusCode == 413) { receipt413 = true; }
        check(receipt413, "ManagementService.ConfirmReceipt enforces dynamic upload.maxFileSizeMb = 1 MB with 413");

        // 6. Enforce proofOfLife.frequencyDays = 15 & proofOfLife.gracePeriodDays = 3
        // Note: "owner" above has a completed handover with death certificate, so test life-confirmation on a fresh Owner!
        var freshOwnerId = 0;
        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            var u = new User
            {
                FullName = "freshowner",
                Email = "freshowner@example.test",
                Status = "Active",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            u.Roles.Add(await db.Roles.SingleAsync(r => r.RoleName == "Owner"));
            db.Users.Add(u);
            await db.SaveChangesAsync();
            freshOwnerId = u.UserId;
        }
        client.DefaultRequestHeaders.Authorization = new("Bearer", issuer.Issue(new(freshOwnerId, Array.Empty<string>())).AccessToken);

        var lifeBefore = (await client.GetFromJsonAsync<LifeConfirmationDto>("/api/owner/life-confirmation"))!;
        check(lifeBefore.FrequencyDays == 15 && lifeBefore.GracePeriodDays == 3,
            "GET /api/owner/life-confirmation reads updated frequencyDays=15 and gracePeriodDays=3");

        var lifeAfter = (await (await client.PostAsync("/api/owner/life-confirmation", null)).Content.ReadFromJsonAsync<LifeConfirmationDto>())!;
        check(lifeAfter.FrequencyDays == 15 && lifeAfter.GracePeriodDays == 3 &&
              lifeAfter.NextDueAt == lifeAfter.LastConfirmedAliveAt!.Value.AddDays(15),
            "POST /api/owner/life-confirmation applies updated frequencyDays=15 and gracePeriodDays=3");

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DigitalVaultDbContext>();
            var mgmt = scope.ServiceProvider.GetRequiredService<ManagementService>();
            var proof = await db.ProofOfLives.SingleAsync(p => p.UserId == freshOwnerId);
            var now = DateTime.UtcNow;
            proof.LastPingAt = now.AddDays(-16); // > 15d frequency, within 3d grace
            proof.NextPingDue = proof.LastPingAt.AddDays(15);
            await db.SaveChangesAsync();

            await mgmt.ProcessOverdueProofOfLives(now, default);
            var warned = await db.ProofOfLives.AsNoTracking().SingleAsync(p => p.UserId == freshOwnerId);
            check(warned.Status == "Warning", "ProcessOverdueProofOfLives uses dynamic frequencyDays=15 to enter Warning");

            proof = await db.ProofOfLives.SingleAsync(p => p.UserId == freshOwnerId);
            proof.LastPingAt = now.AddDays(-19); // > 15 + 3 = 18d
            proof.NextPingDue = proof.LastPingAt.AddDays(15);
            await db.SaveChangesAsync();

            await mgmt.ProcessOverdueProofOfLives(now, default);
            var triggered = await db.ProofOfLives.AsNoTracking().SingleAsync(p => p.UserId == freshOwnerId);
            check(triggered.Status == "Triggered", "ProcessOverdueProofOfLives uses dynamic gracePeriodDays=3 to Trigger");
        }

        // 7. Enforce otp.expiryMinutes = 12 across OtpService and IdentityService
        As("recipient");
        var beforeOtp = DateTime.UtcNow;
        var otpRes = await client.PostAsJsonAsync("/api/beneficiary/otp/request", new { });
        var otpChallenge = (await otpRes.Content.ReadFromJsonAsync<OtpChallenge>())!;
        check(otpRes.StatusCode == HttpStatusCode.OK &&
              sender.LastExpiryMinutes == 12 &&
              otpChallenge.ExpiresAt >= beforeOtp.AddMinutes(11.9) &&
              otpChallenge.ExpiresAt <= DateTime.UtcNow.AddMinutes(12.1),
            "OtpService enforces dynamic otp.expiryMinutes = 12 for beneficiary OTP");

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var identity = scope.ServiceProvider.GetRequiredService<IdentityService>();
            var regChallenge = await identity.RequestRegister(new RegisterInput
            {
                FullName = "OTP Settings User",
                Email = "otpsettings@example.test",
                Password = "Registration123!",
                ConfirmPassword = "Registration123!"
            }, default);
            check(regChallenge.ExpiresInSeconds == 720 && sender.Code.Contains("12 phút"),
                "IdentityService.RequestRegister enforces dynamic otp.expiryMinutes = 12");

            var forgotChallenge = await identity.ForgotPassword(new ForgotPasswordInput { Email = "owner@example.test" }, default);
            check(forgotChallenge.ExpiresInSeconds == 720 && sender.Code.Contains("12 phút"),
                "IdentityService.ForgotPassword enforces dynamic otp.expiryMinutes = 12");
        }

        await app.StopAsync();
    }
}
