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

internal static class AssetTypeTests
{
    public static async Task Run(Action<bool, string> check)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        connection.CreateFunction("sysdatetime", () => DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fffffff"));
        var dbOptions = new DbContextOptionsBuilder<DigitalVaultDbContext>().UseSqlite(connection).Options;

        using var rsa = RSA.Create(2048);
        var certReq = new CertificateRequest("CN=AssetType test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        certReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        certReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyCertSign, true));
        using var cert = certReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        var security = new SecurityOptions
        {
            EncryptionKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            TrustedRootCertificates = new() { cert.ExportCertificatePem() }
        };

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        TestAuthentication.Configure(builder.Configuration);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64))
        });
        builder.Services.AddControllers().AddApplicationPart(typeof(AssetTypesController).Assembly);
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
        builder.Services.AddSingleton<IOtpSender, FakeSender>();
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
        security.SignerCertificates[ids["owner"]] = cert.ExportCertificatePem();
        security.SignerCertificates[ids["legal"]] = cert.ExportCertificatePem();

        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://localhost");
        var issuer = app.Services.GetRequiredService<IAccessTokenIssuer>();
        void As(string name) => client.DefaultRequestHeaders.Authorization = new("Bearer", issuer.Issue(new(ids[name], Array.Empty<string>())).AccessToken);

        // 1. Public/authenticated active asset-types endpoint
        check((await client.GetAsync("/api/asset-types")).StatusCode == HttpStatusCode.Unauthorized,
            "GET /api/asset-types requires authentication");

        As("owner");
        var activeRes = await client.GetAsync("/api/asset-types");
        check(activeRes.StatusCode == HttpStatusCode.OK, "authenticated owner can fetch active asset types");
        var activeTypes = (await activeRes.Content.ReadFromJsonAsync<List<AssetTypeOptionDto>>())!;
        check(activeTypes.Count == 7 && activeTypes[0].Code == "SafeCode" && activeTypes[^1].Code == "Memento",
            "GET /api/asset-types returns the 7 seeded active types in sort order");

        // 2. Admin endpoints enforce Admin role
        check((await client.GetAsync("/api/admin/asset-types")).StatusCode == HttpStatusCode.Forbidden,
            "GET /api/admin/asset-types rejects non-admin");
        check((await client.PostAsJsonAsync("/api/admin/asset-types", new { code = "CryptoWallet", name = "Ví tiền số", sortOrder = 8 })).StatusCode == HttpStatusCode.Forbidden,
            "POST /api/admin/asset-types rejects non-admin");

        // 3. Admin CRUD & validations
        As("admin");
        var adminInitial = (await client.GetFromJsonAsync<List<AdminAssetTypeDto>>("/api/admin/asset-types"))!;
        check(adminInitial.Count == 7 && adminInitial.All(t => t.TypeId > 0 && t.IsActive),
            "GET /api/admin/asset-types returns full seeded metadata");

        check((await client.PostAsJsonAsync("/api/admin/asset-types", new { code = "Bad Code!", name = "Invalid", sortOrder = 8 })).StatusCode == HttpStatusCode.BadRequest,
            "POST /api/admin/asset-types rejects invalid code format");
        check((await client.PostAsJsonAsync("/api/admin/asset-types", new { code = "ValidCode", name = "   ", sortOrder = 8 })).StatusCode == HttpStatusCode.BadRequest,
            "POST /api/admin/asset-types rejects blank name");

        var createRes = await client.PostAsJsonAsync("/api/admin/asset-types", new { code = "CryptoWallet", name = "Ví tiền số", sortOrder = 8 });
        var createdType = (await createRes.Content.ReadFromJsonAsync<AdminAssetTypeDto>())!;
        check(createRes.StatusCode == HttpStatusCode.Created && createdType.Code == "CryptoWallet" && createdType.Name == "Ví tiền số" && createdType.IsActive && createdType.SortOrder == 8,
            "POST /api/admin/asset-types creates new asset type with 201");

        check((await client.PostAsJsonAsync("/api/admin/asset-types", new { code = "CryptoWallet", name = "Trùng", sortOrder = 9 })).StatusCode == HttpStatusCode.Conflict,
            "POST /api/admin/asset-types rejects exact duplicate code with 409");
        check((await client.PostAsJsonAsync("/api/admin/asset-types", new { code = "cryptowallet", name = "Trùng hoa thường", sortOrder = 9 })).StatusCode == HttpStatusCode.Conflict,
            "POST /api/admin/asset-types rejects case-insensitive duplicate code with 409");

        check((await client.PutAsJsonAsync("/api/admin/asset-types/999999", new { name = "Missing" })).StatusCode == HttpStatusCode.NotFound,
            "PUT /api/admin/asset-types/{id} returns 404 for unknown id");
        check((await client.PutAsJsonAsync($"/api/admin/asset-types/{createdType.TypeId}", new { code = "RenamedCode", name = "Ví điện tử" })).StatusCode == HttpStatusCode.BadRequest,
            "PUT /api/admin/asset-types/{id} prevents changing code");

        var disableRes = await client.PutAsJsonAsync($"/api/admin/asset-types/{createdType.TypeId}", new { name = "Ví điện tử", isActive = false, sortOrder = 99 });
        var disabledType = (await disableRes.Content.ReadFromJsonAsync<AdminAssetTypeDto>())!;
        check(disableRes.StatusCode == HttpStatusCode.OK && !disabledType.IsActive && disabledType.SortOrder == 99 && disabledType.Name == "Ví điện tử",
            "PUT /api/admin/asset-types/{id} disables type and updates metadata");

        // Omitting isActive/sortOrder preserves existing values
        var renameOnlyRes = await client.PutAsJsonAsync($"/api/admin/asset-types/{createdType.TypeId}", new { name = "Ví điện tử đã khóa" });
        var renamedOnly = (await renameOnlyRes.Content.ReadFromJsonAsync<AdminAssetTypeDto>())!;
        check(renameOnlyRes.StatusCode == HttpStatusCode.OK && !renamedOnly.IsActive && renamedOnly.SortOrder == 99 && renamedOnly.Name == "Ví điện tử đã khóa",
            "PUT /api/admin/asset-types/{id} preserves isActive and sortOrder when omitted");

        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            check(await db.AuditLogs.AnyAsync(a => a.Action == "CreateAssetType" && a.EntityType == "AssetType" && a.EntityId == createdType.TypeId) &&
                  await db.AuditLogs.AnyAsync(a => a.Action == "UpdateAssetType" && a.EntityType == "AssetType" && a.EntityId == createdType.TypeId),
                "asset type create and update write audit log entries");
        }

        var adminAll = (await client.GetFromJsonAsync<List<AdminAssetTypeDto>>("/api/admin/asset-types"))!;
        check(adminAll.Count == 8 && adminAll.Any(t => t.Code == "CryptoWallet" && !t.IsActive),
            "GET /api/admin/asset-types still lists disabled types");

        // 4. Owner active-type enforcement on create and update
        As("owner");
        var activeAfterDisable = (await client.GetFromJsonAsync<List<AssetTypeOptionDto>>("/api/asset-types"))!;
        check(activeAfterDisable.Count == 7 && activeAfterDisable.All(t => t.Code != "CryptoWallet"),
            "GET /api/asset-types hides disabled types");

        var vault = (await (await client.PostAsJsonAsync("/api/owner/vaults", new { name = "AssetType Vault" })).Content.ReadFromJsonAsync<VaultDto>())!;
        check((await client.PostAsJsonAsync("/api/owner/assets", new { vaultId = vault.VaultId, name = "Disabled Type Asset", type = "CryptoWallet" })).StatusCode == HttpStatusCode.BadRequest,
            "POST /api/owner/assets rejects disabled asset type with 400");
        check((await client.PostAsJsonAsync("/api/owner/assets", new { vaultId = vault.VaultId, name = "Unknown Type Asset", type = "BankAccount" })).StatusCode == HttpStatusCode.BadRequest,
            "POST /api/owner/assets rejects unknown asset type with 400");

        var createdAssetRes = await client.PostAsJsonAsync("/api/owner/assets", new { vaultId = vault.VaultId, name = "Normalized Type Asset", type = "safecode" });
        var createdAsset = (await createdAssetRes.Content.ReadFromJsonAsync<AssetDto>())!;
        check(createdAssetRes.StatusCode == HttpStatusCode.Created && createdAsset.Type == "SafeCode",
            "POST /api/owner/assets normalizes valid active code case-insensitively");

        check((await client.PutAsJsonAsync($"/api/owner/assets/{createdAsset.AssetId}", new { name = "Updated", type = "CryptoWallet" })).StatusCode == HttpStatusCode.BadRequest,
            "PUT /api/owner/assets/{id} rejects disabled asset type with 400");
        check((await client.PutAsJsonAsync($"/api/owner/assets/{createdAsset.AssetId}", new { name = "Updated", type = "NonExistent" })).StatusCode == HttpStatusCode.BadRequest,
            "PUT /api/owner/assets/{id} rejects unknown asset type with 400");
        var updatedAssetRes = await client.PutAsJsonAsync($"/api/owner/assets/{createdAsset.AssetId}", new { name = "Updated Will", type = "Will" });
        var updatedAsset = (await updatedAssetRes.Content.ReadFromJsonAsync<AssetDto>())!;
        check(updatedAssetRes.StatusCode == HttpStatusCode.OK && updatedAsset.Type == "Will",
            "PUT /api/owner/assets/{id} accepts active asset type");

        // 5. Legacy asset with type outside ASSET_TYPES remains readable across Owner, Legal, and Beneficiary endpoints
        int legacyAssetId;
        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            var now = DateTime.UtcNow;
            var legacy = new DigitalAsset
            {
                VaultId = vault.VaultId,
                AssetName = "Legacy Bank Account",
                AssetType = "BankAccount",
                Description = "Legacy asset before ASSET_TYPES",
                Status = "Active",
                CreatedAt = now,
                UpdatedAt = now
            };
            legacy.EncryptionKeys.Add(new EncryptionKey
            {
                EncryptedKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
                Algorithm = "AES-256-GCM",
                KeyVersion = 1,
                Status = "Active",
                CreatedAt = now
            });
            db.DigitalAssets.Add(legacy);
            await db.SaveChangesAsync();
            legacyAssetId = legacy.AssetId;
        }

        var ownerList = (await client.GetFromJsonAsync<PageDto<AssetDto>>("/api/owner/assets"))!;
        var ownerLegacyDetail = (await client.GetFromJsonAsync<AssetDto>($"/api/owner/assets/{legacyAssetId}"))!;
        check(ownerList.Items.Any(a => a.AssetId == legacyAssetId && a.Type == "BankAccount") && ownerLegacyDetail.Type == "BankAccount",
            "legacy asset with non-catalog type remains readable via owner endpoints");

        // Prepare both assets for handover to verify legal and beneficiary read endpoints
        foreach (var targetAssetId in new[] { createdAsset.AssetId, legacyAssetId })
        {
            await client.PostAsJsonAsync($"/api/owner/assets/{targetAssetId}/beneficiaries", new { email = "recipient@example.test", relationship = "Child" });
            using var form = new MultipartFormDataContent();
            var bytes = Encoding.UTF8.GetBytes("asset document");
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new("text/plain");
            form.Add(content, "File", "doc.txt");
            form.Add(new ByteArrayContent(rsa.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)), "Signature", "doc.sig");
            await client.PostAsync($"/api/owner/assets/{targetAssetId}/documents", form);
        }

        await client.PutAsJsonAsync($"/api/owner/vaults/{vault.VaultId}/executor", new { executorId = ids["executor"] });
        var handover = (await (await client.PostAsJsonAsync($"/api/owner/vaults/{vault.VaultId}/handovers", new { })).Content.ReadFromJsonAsync<HandoverDto>())!;

        As("executor");
        await client.PostAsync($"/api/executor/handovers/{handover.RequestId}/accept", null);
        using (var form = new MultipartFormDataContent())
        {
            var pdf = new ByteArrayContent("%PDF-1.7 death proof"u8.ToArray());
            pdf.Headers.ContentType = new("application/pdf");
            form.Add(pdf, "File", "death.pdf");
            await client.PostAsync($"/api/executor/handovers/{handover.RequestId}/death-certificate", form);
        }
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new StringContent(ids["legal"].ToString()), "VerifierId");
            var pdf = new ByteArrayContent("%PDF-1.7 legal"u8.ToArray());
            pdf.Headers.ContentType = new("application/pdf");
            form.Add(pdf, "Evidence", "evidence.pdf");
            await client.PostAsync($"/api/executor/handovers/{handover.RequestId}/legal-verifications", form);
        }

        As("legal");
        var legalAssets = (await client.GetFromJsonAsync<PageDto<LegalAssetDto>>($"/api/legal/handovers/{handover.RequestId}/assets"))!;
        check(legalAssets.Items.Any(a => a.AssetId == legacyAssetId && a.Type == "BankAccount"),
            "legacy asset with non-catalog type remains readable via legal handover assets endpoint");

        using (var form = new MultipartFormDataContent())
        {
            var bytes = Encoding.UTF8.GetBytes("legal-approve");
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new("text/plain");
            form.Add(file, "File", "approve.txt");
            form.Add(new ByteArrayContent(rsa.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)), "Signature", "approve.sig");
            form.Add(new StringContent("Approved"), "Comment");
            await client.PostAsync($"/api/legal/handovers/{handover.RequestId}/approve", form);
        }

        As("recipient");
        var otpChallenge = (await (await client.PostAsJsonAsync("/api/beneficiary/otp/request", new { })).Content.ReadFromJsonAsync<OtpChallenge>())!;
        var otpCode = ((FakeSender)app.Services.GetRequiredService<IOtpSender>()).Code;
        await client.PostAsJsonAsync("/api/beneficiary/otp/verify", new { challengeId = otpChallenge.ChallengeId, code = otpCode });

        var inherited = (await client.GetFromJsonAsync<PageDto<InheritanceDto>>("/api/beneficiary/assets"))!;
        var inheritedLegacy = await client.GetFromJsonAsync<InheritanceDto>($"/api/beneficiary/assets/{legacyAssetId}");
        check(inherited.Items.Any(i => i.Asset.AssetId == legacyAssetId && i.Asset.Type == "BankAccount") && inheritedLegacy?.Asset.Type == "BankAccount",
            "legacy asset with non-catalog type remains readable via beneficiary endpoints");

        await app.StopAsync();
    }
}
