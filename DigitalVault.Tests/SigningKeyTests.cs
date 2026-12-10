using System.Net;
using System.Net.Http.Headers;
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

internal static class SigningKeyTests
{
    public static async Task Run(Action<bool, string> check)
    {
        await RunStep1ApiTests(check);
        await RunStep2SignatureTests(check);
    }

    private static async Task RunStep1ApiTests(Action<bool, string> check)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        connection.CreateFunction("sysdatetime", () => DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fffffff"));
        var dbOptions = new DbContextOptionsBuilder<DigitalVaultDbContext>().UseSqlite(connection).Options;

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        TestAuthentication.Configure(builder.Configuration);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64))
        });

        builder.Services.AddControllers().AddApplicationPart(typeof(SigningKeyController).Assembly);
        builder.Services.AddDbContext<DigitalVaultDbContext>(o => o.UseSqlite(connection));
        builder.Services.AddScoped<IVaultRepository, VaultRepository>();
        builder.Services.AddScoped<IWorkflowRepository, WorkflowRepository>();
        builder.Services.AddScoped<ISigningKeyRepository, SigningKeyRepository>();
        builder.Services.AddScoped<IPaymentRepository, PaymentRepository>();
        builder.Services.AddScoped<IdentityService>();
        builder.Services.AddScoped<SigningKeyService>();
        builder.Services.AddSingleton(new SecurityOptions
        {
            EncryptionKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        });
        builder.Services.AddSingleton<DocumentProtection>();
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

        int ownerId, otherOwnerId, beneficiaryId;
        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            await db.Database.EnsureCreatedAsync();
            await DbInitializer.SeedAsync(db, "TestAdminPass123!");

            async Task<int> CreateUser(string email, string roleName)
            {
                var role = await db.Roles.SingleAsync(r => r.RoleName == roleName);
                var user = new User
                {
                    FullName = roleName + " User",
                    Email = email,
                    Status = "Active",
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                user.Roles.Add(role);
                db.Users.Add(user);
                await db.SaveChangesAsync();
                return user.UserId;
            }

            ownerId = await CreateUser("signing-owner1@example.test", "Owner");
            otherOwnerId = await CreateUser("signing-owner2@example.test", "Owner");
            beneficiaryId = await CreateUser("signing-beneficiary@example.test", "Beneficiary");

            // Hết hạn gói dịch vụ nhưng vẫn phải dùng được API khóa ký
            var freePlan = await db.SubscriptionPlans.FirstAsync();
            db.UserSubscriptions.Add(new UserSubscription
            {
                UserId = ownerId,
                PlanId = freePlan.PlanId,
                StartDate = DateTime.UtcNow.AddDays(-60),
                EndDate = DateTime.UtcNow.AddDays(-1),
                Status = "Expired"
            });
            await db.SaveChangesAsync();
        }

        await app.StartAsync();
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://localhost");
        var issuer = app.Services.GetRequiredService<IAccessTokenIssuer>();

        void As(int userId)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                issuer.Issue(new(userId, Array.Empty<string>())).AccessToken);
        }

        // Chưa đăng nhập bị từ chối 401
        var unauth = await client.GetAsync("/api/signing-keys/current");
        check(unauth.StatusCode == HttpStatusCode.Unauthorized, "signing-keys requires authentication");

        // Chưa có khóa -> 204 NoContent
        As(ownerId);
        var initialGet = await client.GetAsync("/api/signing-keys/current");
        check(initialGet.StatusCode == HttpStatusCode.NoContent, "GET /api/signing-keys/current returns 204 before registration");

        // Từ chối chuỗi rác, khóa 1024-bit, khóa bí mật, và khóa không phải RSA
        foreach (var (badName, badPem) in BadKeyInputs())
        {
            var badResp = await client.PostAsJsonAsync("/api/signing-keys", new { publicKeyPem = badPem });
            var badBody = await badResp.Content.ReadAsStringAsync();
            check(badResp.StatusCode == HttpStatusCode.BadRequest && HasVietnameseText(badBody),
                $"signing key rejects {badName} with 400 Vietnamese message");
        }

        // Đăng ký khóa RSA 2048-bit hợp lệ (ngay cả khi hết hạn gói) -> 201 và lấy lại được
        using var rsaKey1 = RSA.Create(2048);
        var pem1 = rsaKey1.ExportSubjectPublicKeyInfoPem();
        var register1 = await client.PostAsJsonAsync("/api/signing-keys", new { publicKeyPem = pem1 });
        check(register1.StatusCode == HttpStatusCode.Created, "POST /api/signing-keys returns 201 for valid 2048-bit RSA public key");
        var dto1 = (await register1.Content.ReadFromJsonAsync<SigningKeyDto>())!;
        check(dto1.KeyId > 0 && dto1.PublicKeyPem == pem1.Trim() && dto1.CreatedAt != default,
            "POST /api/signing-keys returns keyId, publicKeyPem, createdAt");

        var current1 = await client.GetAsync("/api/signing-keys/current");
        check(current1.StatusCode == HttpStatusCode.OK, "GET /api/signing-keys/current returns 200 after registration");
        var fetched1 = (await current1.Content.ReadFromJsonAsync<SigningKeyDto>())!;
        check(fetched1.KeyId == dto1.KeyId && fetched1.PublicKeyPem == dto1.PublicKeyPem,
            "registered signing key can be retrieved via GET /api/signing-keys/current");

        // Người dùng khác không thấy khóa của ownerId
        As(otherOwnerId);
        var otherCurrent = await client.GetAsync("/api/signing-keys/current");
        check(otherCurrent.StatusCode == HttpStatusCode.NoContent, "user cannot see another user's signing key");

        // Vai trò khác (Beneficiary) cũng đăng ký khóa riêng được
        As(beneficiaryId);
        using var benRsa = RSA.Create(2048);
        var benReg = await client.PostAsJsonAsync("/api/signing-keys", new { publicKeyPem = benRsa.ExportSubjectPublicKeyInfoPem() });
        check(benReg.StatusCode == HttpStatusCode.Created, "any authenticated role can register signing key");

        // Đăng ký lần 2 -> khóa cũ thành Revoked, chỉ khóa mới còn Active, có AuditLog & Notification
        As(ownerId);
        using var rsaKey2 = RSA.Create(3072);
        var pem2 = rsaKey2.ExportSubjectPublicKeyInfoPem();
        var register2 = await client.PostAsJsonAsync("/api/signing-keys", new { publicKeyPem = pem2 });
        check(register2.StatusCode == HttpStatusCode.Created, "second signing key registration returns 201");
        var dto2 = (await register2.Content.ReadFromJsonAsync<SigningKeyDto>())!;
        check(dto2.KeyId != dto1.KeyId && dto2.PublicKeyPem == pem2.Trim(),
            "second registration creates a distinct active key");

        var fetched2 = await (await client.GetAsync("/api/signing-keys/current")).Content.ReadFromJsonAsync<SigningKeyDto>();
        check(fetched2 is not null && fetched2.KeyId == dto2.KeyId,
            "current endpoint returns the newly registered key");

        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            var ownerKeys = await db.UserSigningKeys
                .Where(k => k.UserId == ownerId)
                .OrderBy(k => k.KeyId)
                .ToListAsync();
            check(ownerKeys.Count == 2
                  && ownerKeys[0].Status == "Revoked" && ownerKeys[0].RevokedAt is not null
                  && ownerKeys[1].Status == "Active" && ownerKeys[1].RevokedAt is null,
                "second registration revokes old key and leaves only new key Active");

            var audits = await db.AuditLogs
                .Where(a => a.UserId == ownerId && a.Action == "RegisterSigningKey")
                .ToListAsync();
            check(audits.Count == 2, "signing key registration writes audit logs");

            var notifications = await db.Notifications
                .Where(n => n.UserId == ownerId)
                .ToListAsync();
            check(notifications.Count == 2, "signing key registration creates user notifications");
        }
    }

    private static async Task RunStep2SignatureTests(Action<bool, string> check)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        connection.CreateFunction("sysdatetime", () => DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fffffff"));
        var dbOptions = new DbContextOptionsBuilder<DigitalVaultDbContext>().UseSqlite(connection).Options;

        using var sharedCertKey = RSA.Create(2048);
        var certReq = new CertificateRequest("CN=Legacy Shared Cert", sharedCertKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        certReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        certReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyCertSign, true));
        using var sharedCert = certReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));

        int ownerWithKeyId, ownerWithoutKeyId, executorId, beneficiaryId, verifierId;
        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            await db.Database.EnsureCreatedAsync();
            await DbInitializer.SeedAsync(db, "TestAdminPass123!");

            async Task<int> CreateUser(string email, string roleName)
            {
                var role = await db.Roles.SingleAsync(r => r.RoleName == roleName);
                var user = new User
                {
                    FullName = roleName,
                    Email = email,
                    Status = "Active",
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                user.Roles.Add(role);
                db.Users.Add(user);
                await db.SaveChangesAsync();
                return user.UserId;
            }

            ownerWithKeyId = await CreateUser("owner-key@example.test", "Owner");
            ownerWithoutKeyId = await CreateUser("owner-nokey@example.test", "Owner");
            executorId = await CreateUser("exec-key@example.test", "Executor");
            beneficiaryId = await CreateUser("ben-key@example.test", "Beneficiary");
            verifierId = await CreateUser("verif-key@example.test", "LegalVerifier");
        }

        var sharedEncryptionKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var sharedCertPem = sharedCert.ExportCertificatePem();
        var protectionRequired = new DocumentProtection(new SecurityOptions
        {
            EncryptionKey = sharedEncryptionKey,
            RequireSignature = true,
            SignerCertificates = new Dictionary<int, string>
            {
                [ownerWithKeyId] = sharedCertPem,
                [ownerWithoutKeyId] = sharedCertPem
            }
        });
        var protectionOptional = new DocumentProtection(new SecurityOptions
        {
            EncryptionKey = sharedEncryptionKey,
            RequireSignature = false
        });

        var store = new FakeStore();
        var sender = new FakeSender();
        var emptyConfig = new ConfigurationBuilder().Build();

        async Task<T> RunVaults<T>(DocumentProtection prot, Func<VaultService, SigningKeyService, Task<T>> action)
        {
            await using var db = new DigitalVaultDbContext(dbOptions);
            var signingRepo = new SigningKeyRepository(db);
            var vaultService = new VaultService(new VaultRepository(db), store, prot, sender, emptyConfig, new WorkflowRepository(db), signingKeys: signingRepo);
            var keyService = new SigningKeyService(signingRepo, prot);
            return await action(vaultService, keyService);
        }

        async Task<T> RunManagement<T>(DocumentProtection prot, Func<ManagementService, Task<T>> action)
        {
            await using var db = new DigitalVaultDbContext(dbOptions);
            var signingRepo = new SigningKeyRepository(db);
            var mgmt = new ManagementService(new VaultRepository(db), new WorkflowRepository(db), store, prot, signingKeys: signingRepo);
            return await action(mgmt);
        }

        // Tạo kho và tài sản cho 2 owner
        var vault1 = await RunVaults(protectionRequired, (vs, _) => vs.CreateVault(ownerWithKeyId, new CreateVaultInput { Name = "Kho 1" }, default));
        var asset1 = await RunVaults(protectionRequired, (vs, _) => vs.CreateAsset(ownerWithKeyId, new CreateAssetInput { VaultId = vault1.VaultId, Name = "Tài sản 1", Type = "SafeCode" }, default));
        await RunVaults(protectionRequired, (vs, _) => vs.AssignBeneficiary(ownerWithKeyId, asset1.AssetId, new AssignBeneficiaryInput { Email = "ben-key@example.test", Allocation = 100 }, default));

        var vault2 = await RunVaults(protectionRequired, (vs, _) => vs.CreateVault(ownerWithoutKeyId, new CreateVaultInput { Name = "Kho 2" }, default));
        var asset2 = await RunVaults(protectionRequired, (vs, _) => vs.CreateAsset(ownerWithoutKeyId, new CreateAssetInput { VaultId = vault2.VaultId, Name = "Tài sản 2", Type = "SafeCode" }, default));

        var file = new UploadFile("di-chuc.txt", "text/plain", Encoding.UTF8.GetBytes("Noi dung di chuc bi mat"));

        // Owner chưa có khóa riêng -> vẫn theo cấu hình SignerCertificates cũ
        var legacyUploaded = await RunVaults(protectionRequired, (vs, _) =>
            vs.UploadOwnerDocument(ownerWithoutKeyId, asset2.AssetId, null, file,
                sharedCertKey.SignData(file.Content, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1), default));
        check(legacyUploaded.SignatureValid == true, "user without personal key still uses configured SignerCertificates");

        // Owner chưa có khóa VÀ không có cấu hình SignerCertificates -> báo thông báo đúng spec
        var protectionNoCert = new DocumentProtection(new SecurityOptions
        {
            EncryptionKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            RequireSignature = true
        });
        try
        {
            await RunVaults(protectionNoCert, (vs, _) => vs.UploadOwnerDocument(ownerWithoutKeyId, asset2.AssetId, null, file, new byte[256], default));
            check(false, "unconfigured user without personal key gets required message");
        }
        catch (WorkflowException ex)
        {
            check(ex.StatusCode == 400 && ex.Message == "Bạn chưa tạo khóa ký hoặc chữ ký không khớp.",
                "unconfigured user without personal key gets exact Vietnamese error message");
        }

        // Đăng ký khóa riêng cho ownerWithKeyId, executorId, verifierId, beneficiaryId
        using var ownerKey1 = RSA.Create(2048);
        using var ownerKey2 = RSA.Create(2048);
        using var unrelatedKey = RSA.Create(2048);
        using var executorKey = RSA.Create(2048);
        using var verifierKey = RSA.Create(2048);
        using var beneficiaryKey = RSA.Create(2048);

        await RunVaults(protectionRequired, async (_, ks) =>
        {
            await ks.RegisterAsync(ownerWithKeyId, new RegisterSigningKeyInput { PublicKeyPem = ownerKey1.ExportSubjectPublicKeyInfoPem() }, default);
            await ks.RegisterAsync(executorId, new RegisterSigningKeyInput { PublicKeyPem = executorKey.ExportSubjectPublicKeyInfoPem() }, default);
            await ks.RegisterAsync(verifierId, new RegisterSigningKeyInput { PublicKeyPem = verifierKey.ExportSubjectPublicKeyInfoPem() }, default);
            await ks.RegisterAsync(beneficiaryId, new RegisterSigningKeyInput { PublicKeyPem = beneficiaryKey.ExportSubjectPublicKeyInfoPem() }, default);
            return 0;
        });

        // Có khóa riêng -> khóa chung cấu hình sẵn (SignerCertificates) KHÔNG còn được nhận
        var sharedSig = sharedCertKey.SignData(file.Content, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        try
        {
            await RunVaults(protectionRequired, (vs, _) => vs.UploadOwnerDocument(ownerWithKeyId, asset1.AssetId, null, file, sharedSig, default));
            check(false, "user with personal key must reject configured shared certificate signature");
        }
        catch (WorkflowException ex)
        {
            check(ex.StatusCode == 400 && ex.Message == "Bạn chưa tạo khóa ký hoặc chữ ký không khớp.",
                "user with personal key rejects configured shared certificate signature");
        }

        // Chữ ký bằng khóa người khác bị từ chối
        var wrongSig = unrelatedKey.SignData(file.Content, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        try
        {
            await RunVaults(protectionRequired, (vs, _) => vs.UploadOwnerDocument(ownerWithKeyId, asset1.AssetId, null, file, wrongSig, default));
            check(false, "signature from another user's private key is rejected");
        }
        catch (WorkflowException ex)
        {
            check(ex.StatusCode == 400, "signature from another user's private key is rejected with 400");
        }

        // Chữ ký đúng khóa riêng được nhận
        var ownerSig1 = ownerKey1.SignData(file.Content, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var doc1 = await RunVaults(protectionRequired, (vs, _) => vs.UploadOwnerDocument(ownerWithKeyId, asset1.AssetId, null, file, ownerSig1, default));
        check(doc1.SignatureValid == true, "signature matching user's private key is accepted");

        // Hành vi RequireSignature=false giữ nguyên khi người dùng có khóa riêng (dùng asset2 của ownerWithoutKeyId sau khi đăng ký khóa)
        using var ownerNoKeyPersonal = RSA.Create(2048);
        await RunVaults(protectionOptional, (_, ks) =>
            ks.RegisterAsync(ownerWithoutKeyId, new RegisterSigningKeyInput { PublicKeyPem = ownerNoKeyPersonal.ExportSubjectPublicKeyInfoPem() }, default));
        var unsignedDoc = await RunVaults(protectionOptional, (vs, _) => vs.UploadOwnerDocument(ownerWithoutKeyId, asset2.AssetId, null, file, null, default));
        check(unsignedDoc.SignatureValid is null, "RequireSignature=false still accepts upload without signature even when user has personal key");
        try
        {
            await RunVaults(protectionOptional, (vs, _) => vs.UploadOwnerDocument(ownerWithoutKeyId, asset2.AssetId, null, file, wrongSig, default));
            check(false, "RequireSignature=false still rejects invalid signature when user has personal key");
        }
        catch (WorkflowException ex)
        {
            check(ex.StatusCode == 400, "RequireSignature=false still rejects invalid signature when user has personal key");
        }

        // Đổi sang khóa mới (ownerKey2) -> khóa cũ (ownerKey1) bị thu hồi
        await RunVaults(protectionRequired, (_, ks) =>
            ks.RegisterAsync(ownerWithKeyId, new RegisterSigningKeyInput { PublicKeyPem = ownerKey2.ExportSubjectPublicKeyInfoPem() }, default));

        // Ký tài liệu mới bằng khóa đã thu hồi (ownerKey1) -> bị từ chối
        try
        {
            await RunVaults(protectionRequired, (vs, _) => vs.UploadOwnerDocument(ownerWithKeyId, asset1.AssetId, null, file, ownerSig1, default));
            check(false, "signature made with revoked key is rejected for new upload");
        }
        catch (WorkflowException ex)
        {
            check(ex.StatusCode == 400, "signature made with revoked key is rejected for new upload");
        }

        // Giấy tờ cũ (doc1) vẫn báo hợp lệ sau khi đổi khóa
        var downloadedOldDoc = await RunManagement(protectionRequired, m => m.OwnerDocument(ownerWithKeyId, asset1.AssetId, doc1.DocumentId, default));
        check(downloadedOldDoc.SignatureValid == true && downloadedOldDoc.Content.SequenceEqual(file.Content),
            "previously signed document still verifies as valid after user rotates signing key");

        // Kiểm tra luồng bàn giao đầy đủ (Executor, LegalVerifier, Beneficiary) với khóa riêng của từng vai trò
        await RunManagement(protectionRequired, async m => { await m.AssignExecutor(ownerWithKeyId, vault1.VaultId, new ExecutorInput(executorId), default); return 0; });
        var request = await RunManagement(protectionRequired, m => m.CreateAssignedRequest(executorId, vault1.VaultId, default));
        var execSig = executorKey.SignData(file.Content, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        await RunVaults(protectionRequired, (vs, _) => vs.UploadDeathCertificate(executorId, request.RequestId, file, execSig, default));
        await RunVaults(protectionRequired, (vs, _) => vs.RequestLegal(executorId, request.RequestId, verifierId, "Đề nghị thẩm định", file, execSig, default));

        var verifierSig = verifierKey.SignData(file.Content, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var review = await RunManagement(protectionRequired, m => m.Review(verifierId, request.RequestId, "Approved", new ReviewInput("Hợp lệ"), file, verifierSig, default));
        check(review.Status == "Approved", "legal verifier review accepts signature from verifier's personal key");

        await RunVaults(protectionRequired, async (vs, _) => { await vs.StartHandover(executorId, request.RequestId, default); return 0; });
        await RunVaults(protectionRequired, async (vs, _) => { await vs.Complete(executorId, request.RequestId, file, execSig, default); return 0; });

        var benSig = beneficiaryKey.SignData(file.Content, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var cases = await RunManagement(protectionRequired, m => m.Cases(beneficiaryId, 1, 20, default));
        var receipt = await RunManagement(protectionRequired, m => m.ConfirmReceipt(beneficiaryId, cases.Items.Single().HandoverId, new ReceiptInput("Đã nhận"), file, benSig, default));
        check(receipt.Status == "Confirmed", "beneficiary receipt accepts signature from beneficiary's personal key");
    }

    private static IEnumerable<(string Name, string Pem)> BadKeyInputs()
    {
        yield return ("empty string", "");
        yield return ("garbage text", "not-a-valid-pem-key-at-all");

        using var rsa1024 = RSA.Create(1024);
        yield return ("1024-bit RSA public key", rsa1024.ExportSubjectPublicKeyInfoPem());

        using var rsa5120 = RSA.Create(5120);
        yield return ("5120-bit (> 4096) RSA public key", rsa5120.ExportSubjectPublicKeyInfoPem());

        using var rsa2048 = RSA.Create(2048);
        yield return ("PKCS#8 private key", rsa2048.ExportPkcs8PrivateKeyPem());
        yield return ("RSA private key", rsa2048.ExportRSAPrivateKeyPem());

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        yield return ("non-RSA (ECDSA) public key", ecdsa.ExportSubjectPublicKeyInfoPem());
    }

    private static bool HasVietnameseText(string input)
        => input.Any(c => c > 127);
}
