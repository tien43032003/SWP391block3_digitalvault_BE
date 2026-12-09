using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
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

internal static class HandoverCertificateTests
{
    public static async Task Run(Action<bool, string> check)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        connection.CreateFunction("sysdatetime", () => DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fffffff"));
        var dbOptions = new DbContextOptionsBuilder<DigitalVaultDbContext>().UseSqlite(connection).Options;

        using var rsa = RSA.Create(2048);
        var certReq = new CertificateRequest("CN=Certificate test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        certReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        certReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyCertSign, true));
        using var cert = certReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));

        var encryptionKeyBytes = RandomNumberGenerator.GetBytes(32);
        var security = new SecurityOptions
        {
            EncryptionKey = Convert.ToBase64String(encryptionKeyBytes),
            RequireSignature = false,
            TrustedRootCertificates = new() { cert.ExportCertificatePem() }
        };

        var store = new FakeStore();
        var sender = new FakeSender();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        TestAuthentication.Configure(builder.Configuration);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64))
        });
        builder.Services.AddControllers().AddApplicationPart(typeof(BeneficiaryHandoverController).Assembly);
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
        builder.Services.AddSingleton<IDocumentStore>(store);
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
            foreach (var (name, fullName, role) in new[]
            {
                ("owner", "Nguyễn Văn Chủ", "Owner"),
                ("recipient", "Nguyễn Thị Thụ Hưởng", "Beneficiary"),
                ("otherBeneficiary", "Người Khác", "Beneficiary"),
                ("executor", "Trần Văn Thi Hành", "Executor"),
                ("legal", "Lê Thị Pháp Lý", "LegalVerifier")
            })
            {
                var u = new User
                {
                    FullName = fullName,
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
            foreach (var u in await db.Users.ToListAsync()) ids[u.Email.Split('@')[0]] = u.UserId;
        }

        await app.StartAsync();
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://localhost");
        var issuer = app.Services.GetRequiredService<IAccessTokenIssuer>();
        void As(string name) => client.DefaultRequestHeaders.Authorization = new("Bearer", issuer.Issue(new(ids[name], Array.Empty<string>())).AccessToken);

        // 1. Setup vault, asset, beneficiary, and upload newly hashed document + legacy + mismatched-hash + tampered docs
        As("owner");
        var vault = (await (await client.PostAsJsonAsync("/api/owner/vaults", new { name = "Kho Chứng Thư" })).Content.ReadFromJsonAsync<VaultDto>())!;
        var asset = (await (await client.PostAsJsonAsync("/api/owner/assets", new { vaultId = vault.VaultId, name = "Sổ tiết kiệm VCB", type = "SafeCode" })).Content.ReadFromJsonAsync<AssetDto>())!;
        await client.PostAsJsonAsync($"/api/owner/assets/{asset.AssetId}/beneficiaries", new { email = "recipient@example.test", relationship = "Child" });

        var normalBytes = Encoding.UTF8.GetBytes("Tài liệu chứng thư chính chủ");
        var expectedSha256 = DocumentProtection.ComputeSha256(normalBytes);
        DocumentDto normalDoc;
        using (var form = new MultipartFormDataContent())
        {
            var file = new ByteArrayContent(normalBytes);
            file.Headers.ContentType = new("text/plain");
            form.Add(file, "File", "chinh-chu.txt");
            var res = await client.PostAsync($"/api/owner/assets/{asset.AssetId}/documents", form);
            normalDoc = (await res.Content.ReadFromJsonAsync<DocumentDto>())!;
        }

        // Encrypt a legacy ProtectedDocument payload WITHOUT Sha256 property
        byte[] EncryptRawJson(object payload)
        {
            var plain = JsonSerializer.SerializeToUtf8Bytes(payload);
            var nonce = RandomNumberGenerator.GetBytes(12);
            var tag = new byte[16];
            var cipher = new byte[plain.Length];
            using var aes = new AesGcm(encryptionKeyBytes, 16);
            aes.Encrypt(nonce, plain, cipher, tag);
            return nonce.Concat(tag).Concat(cipher).ToArray();
        }

        var legacyBytes = Encoding.UTF8.GetBytes("Tài liệu cũ không có SHA-256");
        var legacyStorageId = await store.Write(EncryptRawJson(new
        {
            File = new { FileName = "legacy.txt", FileType = "text/plain", Content = legacyBytes },
            SignerId = ids["owner"],
            Signature = (byte[]?)null
        }), default);

        var mismatchedBytes = Encoding.UTF8.GetBytes("Tài liệu bị thay đổi nội dung");
        var mismatchedStorageId = await store.Write(EncryptRawJson(new
        {
            File = new { FileName = "mismatched.txt", FileType = "text/plain", Content = mismatchedBytes },
            SignerId = ids["owner"],
            Signature = (byte[]?)null,
            Sha256 = new string('0', 64)
        }), default);

        var tamperedStorageId = await store.Write(EncryptRawJson(new
        {
            File = new { FileName = "tampered.txt", FileType = "text/plain", Content = Encoding.UTF8.GetBytes("Sẽ bị sửa sau khi duyệt") },
            SignerId = ids["owner"],
            Signature = (byte[]?)null
        }), default);

        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            var now = DateTime.UtcNow;
            db.AssetDocuments.AddRange(
                new AssetDocument { AssetId = asset.AssetId, FileName = "legacy.txt", FileType = "text/plain", StoragePath = legacyStorageId, IsEncrypted = true, UploadedBy = ids["owner"], Status = "Active", UploadedAt = now },
                new AssetDocument { AssetId = asset.AssetId, FileName = "mismatched.txt", FileType = "text/plain", StoragePath = mismatchedStorageId, IsEncrypted = true, UploadedBy = ids["owner"], Status = "Active", UploadedAt = now },
                new AssetDocument { AssetId = asset.AssetId, FileName = "tampered.txt", FileType = "text/plain", StoragePath = tamperedStorageId, IsEncrypted = true, UploadedBy = ids["owner"], Status = "Active", UploadedAt = now });
            await db.SaveChangesAsync();
        }

        // Owner download -> DownloadDocument audit on AssetDocument
        var ownerDl = await client.GetAsync($"/api/owner/assets/{asset.AssetId}/documents/{normalDoc.DocumentId}/content");
        check(ownerDl.StatusCode == HttpStatusCode.OK, "owner downloads asset document");

        // 2. Run handover workflow
        await client.PutAsJsonAsync($"/api/owner/vaults/{vault.VaultId}/executor", new { executorId = ids["executor"] });
        var handover = (await (await client.PostAsJsonAsync($"/api/owner/vaults/{vault.VaultId}/handovers", new { })).Content.ReadFromJsonAsync<HandoverDto>())!;

        As("executor");
        await client.PostAsync($"/api/executor/handovers/{handover.RequestId}/accept", null);
        DocumentDto deathDoc;
        using (var form = new MultipartFormDataContent())
        {
            var pdf = new ByteArrayContent("%PDF-1.7 death proof"u8.ToArray());
            pdf.Headers.ContentType = new("application/pdf");
            form.Add(pdf, "File", "death.pdf");
            deathDoc = (await (await client.PostAsync($"/api/executor/handovers/{handover.RequestId}/death-certificate", form)).Content.ReadFromJsonAsync<DocumentDto>())!;
        }

        // Executor download -> DownloadDocument audit on HandoverDocument
        var execDl = await client.GetAsync($"/api/executor/handovers/{handover.RequestId}/documents/{deathDoc.DocumentId}/content");
        check(execDl.StatusCode == HttpStatusCode.OK, "executor downloads handover document");

        using (var form = new MultipartFormDataContent())
        {
            form.Add(new StringContent(ids["legal"].ToString()), "VerifierId");
            var pdf = new ByteArrayContent("%PDF-1.7 legal evidence"u8.ToArray());
            pdf.Headers.ContentType = new("application/pdf");
            form.Add(pdf, "Evidence", "evidence.pdf");
            await client.PostAsync($"/api/executor/handovers/{handover.RequestId}/legal-verifications", form);
        }

        As("legal");
        // Legal download -> DownloadDocument audit on HandoverDocument
        var legalDl = await client.GetAsync($"/api/legal/handovers/{handover.RequestId}/documents/{deathDoc.DocumentId}/content");
        check(legalDl.StatusCode == HttpStatusCode.OK, "legal verifier downloads handover document");

        using (var form = new MultipartFormDataContent())
        {
            var txt = new ByteArrayContent("approval decision"u8.ToArray());
            txt.Headers.ContentType = new("text/plain");
            form.Add(txt, "File", "approve.txt");
            form.Add(new StringContent("Hợp lệ"), "Comment");
            await client.PostAsync($"/api/legal/handovers/{handover.RequestId}/approve", form);
        }

        As("executor");
        await client.PostAsJsonAsync($"/api/executor/handovers/{handover.RequestId}/start", new { });
        using (var form = new MultipartFormDataContent())
        {
            var txt = new ByteArrayContent("completed"u8.ToArray());
            txt.Headers.ContentType = new("text/plain");
            form.Add(txt, "File", "complete.txt");
            await client.PostAsync($"/api/executor/handovers/{handover.RequestId}/complete", form);
        }

        // 3. Beneficiary OTP gate, downloads, receipt, and certificate
        As("recipient");
        var otpChallenge = (await (await client.PostAsJsonAsync("/api/beneficiary/otp/request", new { })).Content.ReadFromJsonAsync<OtpChallenge>())!;
        var recipientOtpCode = sender.Code;
        var casesBeforeOtp = await client.GetAsync("/api/beneficiary/handovers");
        check(casesBeforeOtp.StatusCode == HttpStatusCode.Forbidden, "beneficiary endpoints require OTP verification");

        int caseId;
        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            caseId = (await db.HandoverCases.SingleAsync(c => c.RequestId == handover.RequestId)).HandoverId;
        }
        check((await client.GetAsync($"/api/beneficiary/handovers/{caseId}/certificate")).StatusCode == HttpStatusCode.Forbidden,
            "GET /api/beneficiary/handovers/{handoverId}/certificate requires OTP verification (403)");

        await client.PostAsJsonAsync("/api/beneficiary/otp/verify", new { challengeId = otpChallenge.ChallengeId, code = recipientOtpCode });
        var recipientAuth = client.DefaultRequestHeaders.Authorization;

        // Beneficiary downloads (AssetDocument and HandoverDocument)
        var benAssetDl = await client.GetAsync($"/api/beneficiary/assets/{asset.AssetId}/documents/{normalDoc.DocumentId}/content");
        var benCaseDl = await client.GetAsync($"/api/beneficiary/handovers/{caseId}/documents/{deathDoc.DocumentId}/content");
        check(benAssetDl.StatusCode == HttpStatusCode.OK && benCaseDl.StatusCode == HttpStatusCode.OK,
            "beneficiary downloads both asset document and handover document");

        // Confirm receipt
        using (var form = new MultipartFormDataContent())
        {
            var txt = new ByteArrayContent("Đã nhận"u8.ToArray());
            txt.Headers.ContentType = new("text/plain");
            form.Add(txt, "File", "receipt.txt");
            form.Add(new StringContent("Đã nhận đủ"), "Note");
            await client.PostAsync($"/api/beneficiary/handovers/{caseId}/receipt", form);
        }

        // Unrelated beneficiary denied (404)
        As("otherBeneficiary");
        var otherOtp = (await (await client.PostAsJsonAsync("/api/beneficiary/otp/request", new { })).Content.ReadFromJsonAsync<OtpChallenge>())!;
        await client.PostAsJsonAsync("/api/beneficiary/otp/verify", new { challengeId = otherOtp.ChallengeId, code = sender.Code });
        check((await client.GetAsync($"/api/beneficiary/handovers/{caseId}/certificate")).StatusCode == HttpStatusCode.NotFound,
            "unrelated beneficiary cannot access handover certificate (404)");

        // Tamper the encrypted blob of tampered.txt after legal approval & completion to verify certificate integrity reporting
        store.Files[tamperedStorageId][^1] ^= 1;

        // Target beneficiary retrieves certificate using their OTP-verified session
        client.DefaultRequestHeaders.Authorization = recipientAuth;
        var certRes = await client.GetAsync($"/api/beneficiary/handovers/{caseId}/certificate");
        check(certRes.StatusCode == HttpStatusCode.OK, "beneficiary retrieves handover certificate (200)");
        var certificate = (await certRes.Content.ReadFromJsonAsync<HandoverCertificateDto>())!;

        check(certificate.HandoverId == caseId &&
              certificate.AssetName == "Sổ tiết kiệm VCB" &&
              certificate.BeneficiaryName == "Nguyễn Thị Thụ Hưởng" &&
              certificate.CompletedAt is not null &&
              certificate.ReceivedAt is not null,
            "certificate returns handover metadata, completedAt, and receivedAt");

        var docNormal = certificate.Documents.Single(d => d.FileName == "chinh-chu.txt");
        var docLegacy = certificate.Documents.Single(d => d.FileName == "legacy.txt");
        var docMismatch = certificate.Documents.Single(d => d.FileName == "mismatched.txt");
        var docTampered = certificate.Documents.Single(d => d.FileName == "tampered.txt");

        check(docNormal.Sha256 == expectedSha256 && docNormal.Intact == true,
            "newly uploaded document stores lowercase SHA-256 and verifies intact=true");
        check(docLegacy.Sha256 is null && docLegacy.Intact is null,
            "legacy ProtectedDocument without Sha256 returns sha256=null and intact=null");
        check(docMismatch.Sha256 == new string('0', 64) && docMismatch.Intact == false,
            "document with mismatched stored SHA-256 returns intact=false");
        check(docTampered.Sha256 is null && docTampered.Intact == false,
            "tampered encrypted document returns intact=false");

        var actions = certificate.History.Select(h => h.Action).ToArray();
        check(certificate.History.Select(h => h.At).SequenceEqual(certificate.History.Select(h => h.At).OrderBy(x => x)),
            "certificate history is ordered chronologically");
        check(actions.All(a => !a.All(c => c < 128)),
            "all certificate history actions are in Vietnamese");
        check(certificate.History.Any(h => h.Action == "Khởi tạo yêu cầu bàn giao" && h.ActorName == "Nguyễn Văn Chủ") &&
              certificate.History.Any(h => h.Action == "Người thi hành tiếp nhận hồ sơ bàn giao" && h.ActorName == "Trần Văn Thi Hành") &&
              certificate.History.Any(h => h.Action == "Gửi yêu cầu thẩm định pháp lý" && h.ActorName == "Trần Văn Thi Hành") &&
              certificate.History.Any(h => h.Action == "Thẩm định pháp lý chấp thuận" && h.ActorName == "Lê Thị Pháp Lý") &&
              certificate.History.Any(h => h.Action == "Bắt đầu bàn giao tài sản" && h.ActorName == "Trần Văn Thi Hành") &&
              certificate.History.Any(h => h.Action == "Hoàn tất bàn giao tài sản" && h.ActorName == "Trần Văn Thi Hành") &&
              certificate.History.Any(h => h.Action == "Người thụ hưởng xác nhận đã nhận tài sản" && h.ActorName == "Nguyễn Thị Thụ Hưởng") &&
              certificate.History.Any(h => h.Action == "Xem/Tải tài liệu tài sản"),
            "certificate history includes full Vietnamese lifecycle events and actor names");

        // 4. Verify all 5 DownloadDocument audit rows + ViewHandoverCertificate audit row
        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            var downloads = await db.AuditLogs.Where(a => a.Action == "DownloadDocument" && a.Result == "Success").ToListAsync();
            check(downloads.Any(a => a.UserId == ids["owner"] && a.EntityType == "AssetDocument" && a.EntityId == normalDoc.DocumentId),
                "owner document download writes DownloadDocument audit log");
            check(downloads.Any(a => a.UserId == ids["executor"] && a.EntityType == "HandoverDocument" && a.EntityId == deathDoc.DocumentId),
                "executor handover document download writes DownloadDocument audit log");
            check(downloads.Any(a => a.UserId == ids["legal"] && a.EntityType == "HandoverDocument" && a.EntityId == deathDoc.DocumentId),
                "legal verifier handover document download writes DownloadDocument audit log");
            check(downloads.Any(a => a.UserId == ids["recipient"] && a.EntityType == "AssetDocument" && a.EntityId == normalDoc.DocumentId),
                "beneficiary asset document download writes DownloadDocument audit log");
            check(downloads.Any(a => a.UserId == ids["recipient"] && a.EntityType == "HandoverDocument" && a.EntityId == deathDoc.DocumentId),
                "beneficiary handover document download writes DownloadDocument audit log");
            check(await db.AuditLogs.AnyAsync(a => a.Action == "ViewHandoverCertificate" && a.EntityType == "HandoverCase" && a.EntityId == caseId && a.UserId == ids["recipient"]),
                "certificate view writes ViewHandoverCertificate audit log");
        }

        await app.StopAsync();
    }
}
