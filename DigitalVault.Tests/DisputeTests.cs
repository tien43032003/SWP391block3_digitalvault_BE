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
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

internal static class DisputeTests
{
    public static async Task Run(Action<bool, string> check)
    {
        // 1. Relationship tier mapping across all 10 canonical values + fallback
        check(RelationshipHelper.GetTier("Spouse") == 1 &&
              RelationshipHelper.GetTier("Parent") == 1 &&
              RelationshipHelper.GetTier("Child") == 1,
            "Tier 1 maps Spouse, Parent, Child");
        check(RelationshipHelper.GetTier("Grandparent") == 2 &&
              RelationshipHelper.GetTier("Sibling") == 2 &&
              RelationshipHelper.GetTier("Grandchild") == 2,
            "Tier 2 maps Grandparent, Sibling, Grandchild");
        check(RelationshipHelper.GetTier("GreatGrandparent") == 3 &&
              RelationshipHelper.GetTier("UncleAunt") == 3 &&
              RelationshipHelper.GetTier("NieceNephew") == 3,
            "Tier 3 maps GreatGrandparent, UncleAunt, NieceNephew");
        check(RelationshipHelper.GetTier("Other") == 4 &&
              RelationshipHelper.GetTier(null) == 4 &&
              RelationshipHelper.GetTier("UnknownLegacy") == 4,
            "Tier 4 maps Other and fallback values");

        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        connection.CreateFunction("sysdatetime", () => DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fffffff"));
        var dbOptions = new DbContextOptionsBuilder<DigitalVaultDbContext>().UseSqlite(connection).Options;

        using var rsa = RSA.Create(2048);
        var certReq = new CertificateRequest("CN=Dispute test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        certReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        certReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyCertSign, true));
        using var cert = certReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));

        var security = new SecurityOptions
        {
            EncryptionKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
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
        builder.Services.AddControllers().AddApplicationPart(typeof(LegalController).Assembly);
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
            foreach (var (key, fullName, role) in new[]
            {
                ("owner", "Chủ Sở Hữu", "Owner"),
                ("co1", "Người Thụ Hưởng Khác", "Beneficiary"),
                ("co2", "Con Ruột", "Beneficiary"),
                ("co3", "Anh Chị Em", "Beneficiary"),
                ("outsider", "Người Ngoài", "Beneficiary"),
                ("executor", "Người Thi Hành", "Executor"),
                ("legal", "Thẩm Định Viên 1", "LegalVerifier"),
                ("legal2", "Thẩm Định Viên 2", "LegalVerifier")
            })
            {
                var u = new User
                {
                    FullName = fullName,
                    Email = key + "@example.test",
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
            ids["admin"] = (await db.Users.SingleAsync(u => u.Email == "admin@DigitalVault.com")).UserId;
        }

        await app.StartAsync();
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://localhost");
        var issuer = app.Services.GetRequiredService<IAccessTokenIssuer>();
        System.Net.Http.Headers.AuthenticationHeaderValue TokenFor(string key) =>
            new("Bearer", issuer.Issue(new(ids[key], Array.Empty<string>())).AccessToken);
        void As(string key) => client.DefaultRequestHeaders.Authorization = TokenFor(key);

        // 2. Setup vault, asset, 3 co-owners (Tiers 4, 1, 2), document, and complete handover
        As("owner");
        var vault = (await (await client.PostAsJsonAsync("/api/owner/vaults", new { name = "Kho Tranh Chấp" })).Content.ReadFromJsonAsync<VaultDto>())!;
        var asset = (await (await client.PostAsJsonAsync("/api/owner/assets", new { vaultId = vault.VaultId, name = "Nhà Đất", type = "SafeCode" })).Content.ReadFromJsonAsync<AssetDto>())!;
        await client.PostAsJsonAsync($"/api/owner/assets/{asset.AssetId}/beneficiaries", new { email = "co1@example.test", relationship = "Other" });
        await client.PostAsJsonAsync($"/api/owner/assets/{asset.AssetId}/beneficiaries", new { email = "co2@example.test", relationship = "Child" });
        await client.PostAsJsonAsync($"/api/owner/assets/{asset.AssetId}/beneficiaries", new { email = "co3@example.test", relationship = "Sibling" });

        DocumentDto assetDoc;
        using (var form = new MultipartFormDataContent())
        {
            var txt = new ByteArrayContent("Giấy tờ tài sản"u8.ToArray());
            txt.Headers.ContentType = new("text/plain");
            form.Add(txt, "File", "so-do.txt");
            assetDoc = (await (await client.PostAsync($"/api/owner/assets/{asset.AssetId}/documents", form)).Content.ReadFromJsonAsync<DocumentDto>())!;
        }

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
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new StringContent(ids["legal"].ToString()), "VerifierId");
            var pdf = new ByteArrayContent("%PDF-1.7 legal"u8.ToArray());
            pdf.Headers.ContentType = new("application/pdf");
            form.Add(pdf, "Evidence", "evidence.pdf");
            await client.PostAsync($"/api/executor/handovers/{handover.RequestId}/legal-verifications", form);
        }

        As("legal");
        using (var form = new MultipartFormDataContent())
        {
            var txt = new ByteArrayContent("approved"u8.ToArray());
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

        int case1, case2;
        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            var cases = await db.HandoverCases.Include(c => c.Assignment).Where(c => c.RequestId == handover.RequestId).ToListAsync();
            case1 = cases.Single(c => c.Assignment.BeneficiaryId == ids["co1"]).HandoverId;
            case2 = cases.Single(c => c.Assignment.BeneficiaryId == ids["co2"]).HandoverId;
        }

        // Helper to authenticate + OTP verify a beneficiary and retain their OTP-verified session token
        async Task<System.Net.Http.Headers.AuthenticationHeaderValue> VerifiedBeneficiaryToken(string key)
        {
            client.DefaultRequestHeaders.Authorization = TokenFor(key);
            var otp = (await (await client.PostAsJsonAsync("/api/beneficiary/otp/request", new { })).Content.ReadFromJsonAsync<OtpChallenge>())!;
            await client.PostAsJsonAsync("/api/beneficiary/otp/verify", new { challengeId = otp.ChallengeId, code = sender.Code });
            return client.DefaultRequestHeaders.Authorization!;
        }

        // 3. OTP and role / ownership guards
        As("co1");
        check((await client.PostAsJsonAsync($"/api/beneficiary/handovers/{case1}/disputes", new { reason = "Chưa OTP" })).StatusCode == HttpStatusCode.Forbidden,
            "POST dispute requires OTP verification (403)");
        check((await client.GetAsync($"/api/beneficiary/handovers/{case1}/disputes")).StatusCode == HttpStatusCode.Forbidden,
            "GET disputes requires OTP verification (403)");

        var co1Auth = await VerifiedBeneficiaryToken("co1");
        var co2Auth = await VerifiedBeneficiaryToken("co2");
        var outsiderAuth = await VerifiedBeneficiaryToken("outsider");

        As("owner");
        check((await client.PostAsJsonAsync($"/api/beneficiary/handovers/{case1}/disputes", new { reason = "Non-beneficiary" })).StatusCode == HttpStatusCode.Forbidden,
            "non-Beneficiary role cannot raise dispute (403)");

        client.DefaultRequestHeaders.Authorization = outsiderAuth;
        check((await client.PostAsJsonAsync($"/api/beneficiary/handovers/{case1}/disputes", new { reason = "Unrelated" })).StatusCode == HttpStatusCode.NotFound,
            "unrelated beneficiary cannot raise dispute on another asset (404)");
        check((await client.GetAsync($"/api/beneficiary/handovers/{case1}/disputes")).StatusCode == HttpStatusCode.NotFound,
            "unrelated beneficiary cannot read disputes on another asset (404)");

        // 4. Reason validation & raising first dispute (default dispute.reviewDays = 7)
        client.DefaultRequestHeaders.Authorization = co1Auth;
        check((await client.PostAsJsonAsync($"/api/beneficiary/handovers/{case1}/disputes", new { reason = "   " })).StatusCode == HttpStatusCode.BadRequest,
            "dispute rejects blank reason (400)");
        check((await client.PostAsJsonAsync($"/api/beneficiary/handovers/{case1}/disputes", new { reason = new string('x', 2001) })).StatusCode == HttpStatusCode.BadRequest,
            "dispute rejects overlong reason (400)");
        check((await client.PostAsJsonAsync($"/api/beneficiary/handovers/{case1}/disputes", new { reason = "Valid", extra = "bad" })).StatusCode == HttpStatusCode.BadRequest,
            "dispute rejects unmapped fields (400)");

        var raise1Res = await client.PostAsJsonAsync($"/api/beneficiary/handovers/{case1}/disputes", new { reason = "Cần kiểm tra lại quyền đồng sở hữu" });
        var dispute1 = (await raise1Res.Content.ReadFromJsonAsync<DisputeDto>())!;
        check(raise1Res.StatusCode == HttpStatusCode.Created &&
              dispute1.DisputeId > 0 &&
              dispute1.RequestId == handover.RequestId &&
              dispute1.AssetId == asset.AssetId &&
              dispute1.AssetName == "Nhà Đất" &&
              dispute1.RaisedByName == "Người Thụ Hưởng Khác" &&
              dispute1.Relationship == "Other" &&
              dispute1.Tier == 4 &&
              dispute1.Status == "Open" &&
              dispute1.Resolution is null &&
              dispute1.CreatedAt.Kind == DateTimeKind.Utc &&
              dispute1.DueAt == dispute1.CreatedAt.AddDays(7),
            "raising dispute returns 201 DisputeDto with tier 4 and default dueAt = createdAt + 7d");

        check(dispute1.CoOwners.Count == 3 &&
              dispute1.CoOwners[0].Relationship == "Child" && dispute1.CoOwners[0].Tier == 1 &&
              dispute1.CoOwners[1].Relationship == "Sibling" && dispute1.CoOwners[1].Tier == 2 &&
              dispute1.CoOwners[2].Relationship == "Other" && dispute1.CoOwners[2].Tier == 4,
            "dispute coOwners are sorted ascending by relationship tier");

        check((await client.PostAsJsonAsync($"/api/beneficiary/handovers/{case1}/disputes", new { reason = "Khiếu nại trùng" })).StatusCode == HttpStatusCode.Conflict,
            "duplicate Open dispute by same beneficiary on same asset returns 409");

        // Concurrent duplicate Open dispute race check
        var raceOptions = new DbContextOptionsBuilder<DigitalVaultDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(new DisputeRace(dbOptions, ids["co1"], case1, app.Services))
            .Options;
        await using (var raceDb = new DigitalVaultDbContext(raceOptions))
        {
            var settingsSvc = app.Services.CreateAsyncScope().ServiceProvider.GetRequiredService<ISystemSettingsService>();
            var raceMgmt = new ManagementService(new VaultRepository(raceDb), new WorkflowRepository(raceDb), store, new DocumentProtection(security), settingsSvc);
            var raceBlocked = false;
            try
            {
                await raceMgmt.CreateDispute(ids["co1"], case1, new CreateDisputeInput { Reason = "Competing race" }, default);
            }
            catch (WorkflowException ex) when (ex.StatusCode == 409) { raceBlocked = true; }
            catch (RepositoryConflictException) { raceBlocked = true; }
            check(raceBlocked, "concurrent Open dispute check blocks duplicate open dispute");
        }

        // 5. Update dispute.reviewDays = 14 and let co-owner 2 raise their own Open dispute
        As("admin");
        await client.PutAsJsonAsync("/api/admin/settings", new { items = new[] { new { key = SystemSettingKeys.DisputeReviewDays, value = "14" } } });

        client.DefaultRequestHeaders.Authorization = co2Auth;
        var raise2Res = await client.PostAsJsonAsync($"/api/beneficiary/handovers/{case2}/disputes", new { reason = "Tôi là con ruột, đề nghị ưu tiên xác minh" });
        var dispute2 = (await raise2Res.Content.ReadFromJsonAsync<DisputeDto>())!;
        check(raise2Res.StatusCode == HttpStatusCode.Created &&
              dispute2.Tier == 1 &&
              dispute2.Relationship == "Child" &&
              dispute2.DueAt == dispute2.CreatedAt.AddDays(14),
            "second co-owner raises independent Open dispute with Tier 1 and custom dueAt = createdAt + 14d");

        var case2Disputes = (await client.GetFromJsonAsync<List<DisputeDto>>($"/api/beneficiary/handovers/{case2}/disputes"))!;
        check(case2Disputes.Count == 2, "GET /api/beneficiary/handovers/{handoverId}/disputes lists all disputes on the asset");

        // 6. 409 Block on downloads and receipt confirmation while Open dispute exists
        As("owner");
        check((await client.GetAsync($"/api/owner/assets/{asset.AssetId}/documents/{assetDoc.DocumentId}/content")).StatusCode == HttpStatusCode.Conflict,
            "open dispute blocks owner from downloading asset document (409)");

        client.DefaultRequestHeaders.Authorization = co1Auth;
        check((await client.GetAsync($"/api/beneficiary/assets/{asset.AssetId}/documents/{assetDoc.DocumentId}/content")).StatusCode == HttpStatusCode.Conflict,
            "open dispute blocks raiser from downloading asset document (409)");
        check((await client.GetAsync($"/api/beneficiary/handovers/{case1}/documents/{deathDoc.DocumentId}/content")).StatusCode == HttpStatusCode.Conflict,
            "open dispute blocks raiser from downloading handover document (409)");
        using (var form = new MultipartFormDataContent())
        {
            var txt = new ByteArrayContent("receipt"u8.ToArray());
            txt.Headers.ContentType = new("text/plain");
            form.Add(txt, "File", "receipt.txt");
            check((await client.PostAsync($"/api/beneficiary/handovers/{case1}/receipt", form)).StatusCode == HttpStatusCode.Conflict,
                "open dispute blocks raiser from confirming receipt (409)");
        }

        client.DefaultRequestHeaders.Authorization = co2Auth;
        check((await client.GetAsync($"/api/beneficiary/assets/{asset.AssetId}/documents/{assetDoc.DocumentId}/content")).StatusCode == HttpStatusCode.Conflict,
            "open dispute blocks co-owner from downloading asset document (409)");
        check((await client.GetAsync($"/api/beneficiary/handovers/{case2}/documents/{deathDoc.DocumentId}/content")).StatusCode == HttpStatusCode.Conflict,
            "open dispute blocks co-owner from downloading handover document (409)");
        using (var form = new MultipartFormDataContent())
        {
            var txt = new ByteArrayContent("receipt"u8.ToArray());
            txt.Headers.ContentType = new("text/plain");
            form.Add(txt, "File", "receipt.txt");
            check((await client.PostAsync($"/api/beneficiary/handovers/{case2}/receipt", form)).StatusCode == HttpStatusCode.Conflict,
                "open dispute blocks co-owner from confirming receipt (409)");
        }

        // LegalVerifier can still inspect handover evidence while dispute is Open
        As("legal");
        check((await client.GetAsync($"/api/legal/handovers/{handover.RequestId}/documents/{deathDoc.DocumentId}/content")).StatusCode == HttpStatusCode.OK,
            "assigned LegalVerifier can still download handover evidence during Open dispute");

        // 7. Legal dispute queue & resolution endpoints
        foreach (var nonLegal in new[] { "owner", "executor", "co1" })
        {
            As(nonLegal);
            check((await client.GetAsync("/api/legal/disputes")).StatusCode == HttpStatusCode.Forbidden,
                $"GET /api/legal/disputes rejects {nonLegal} (403)");
            check((await client.PostAsJsonAsync($"/api/legal/disputes/{dispute1.DisputeId}/resolve", new { status = "Resolved", resolution = "No" })).StatusCode == HttpStatusCode.Forbidden,
                $"POST /api/legal/disputes/{{id}}/resolve rejects {nonLegal} (403)");
        }

        As("legal2");
        var unassignedList = (await client.GetFromJsonAsync<List<DisputeDto>>("/api/legal/disputes"))!;
        check(unassignedList.Count == 0, "unassigned LegalVerifier sees empty dispute queue");
        check((await client.PostAsJsonAsync($"/api/legal/disputes/{dispute1.DisputeId}/resolve", new { status = "Resolved", resolution = "Unauthorized" })).StatusCode == HttpStatusCode.NotFound,
            "unassigned LegalVerifier cannot resolve dispute (404)");

        As("legal");
        var openDisputes = (await client.GetFromJsonAsync<List<DisputeDto>>("/api/legal/disputes?status=Open"))!;
        check(openDisputes.Count == 2 && openDisputes.All(d => d.CoOwners.Count == 3),
            "assigned LegalVerifier sees both Open disputes with co-owner tiers");
        check((await client.GetFromJsonAsync<List<DisputeDto>>("/api/legal/disputes?status=Resolved"))!.Count == 0,
            "status=Resolved filter excludes Open disputes");
        check((await client.GetAsync("/api/legal/disputes?status=InvalidStatus")).StatusCode == HttpStatusCode.BadRequest,
            "GET /api/legal/disputes rejects invalid status filter (400)");

        check((await client.PostAsJsonAsync($"/api/legal/disputes/{dispute1.DisputeId}/resolve", new { status = "Open", resolution = "Invalid" })).StatusCode == HttpStatusCode.BadRequest,
            "resolve rejects invalid status (400)");
        check((await client.PostAsJsonAsync($"/api/legal/disputes/{dispute1.DisputeId}/resolve", new { status = "Resolved", resolution = "   " })).StatusCode == HttpStatusCode.BadRequest,
            "resolve rejects blank resolution (400)");

        var resolve1Res = await client.PostAsJsonAsync($"/api/legal/disputes/{dispute1.DisputeId}/resolve", new { status = "Resolved", resolution = "Đã đối chiếu hồ sơ đồng sở hữu" });
        var resolved1 = (await resolve1Res.Content.ReadFromJsonAsync<DisputeDto>())!;
        check(resolve1Res.StatusCode == HttpStatusCode.OK && resolved1.Status == "Resolved" && resolved1.Resolution == "Đã đối chiếu hồ sơ đồng sở hữu",
            "assigned LegalVerifier resolves dispute1 (200)");
        check((await client.PostAsJsonAsync($"/api/legal/disputes/{dispute1.DisputeId}/resolve", new { status = "Rejected", resolution = "Repeat" })).StatusCode == HttpStatusCode.Conflict,
            "resolving already resolved dispute returns 409");

        // Second dispute is still Open -> downloads still blocked
        client.DefaultRequestHeaders.Authorization = co1Auth;
        check((await client.GetAsync($"/api/beneficiary/assets/{asset.AssetId}/documents/{assetDoc.DocumentId}/content")).StatusCode == HttpStatusCode.Conflict,
            "remaining Open dispute on asset still blocks downloads (409)");

        // Reject second dispute -> all disputes closed
        As("legal");
        var resolve2Res = await client.PostAsJsonAsync($"/api/legal/disputes/{dispute2.DisputeId}/resolve", new { status = "Rejected", resolution = "Không đủ căn cứ bổ sung" });
        var rejected2 = (await resolve2Res.Content.ReadFromJsonAsync<DisputeDto>())!;
        check(resolve2Res.StatusCode == HttpStatusCode.OK && rejected2.Status == "Rejected",
            "assigned LegalVerifier rejects dispute2 (200)");
        check((await client.GetFromJsonAsync<List<DisputeDto>>("/api/legal/disputes?status=Open"))!.Count == 0 &&
              (await client.GetFromJsonAsync<List<DisputeDto>>("/api/legal/disputes?status=Rejected"))!.Single().DisputeId == dispute2.DisputeId,
            "legal dispute status filters reflect Resolved/Rejected state");

        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            check(await db.AuditLogs.CountAsync(a => a.Action == "CreateDispute" && a.EntityType == "Dispute") == 2 &&
                  await db.AuditLogs.CountAsync(a => a.Action == "ResolveDispute" && a.EntityType == "Dispute") == 2 &&
                  await db.Notifications.AnyAsync(n => n.UserId == ids["legal"] && n.Type == "Dispute") &&
                  await db.Notifications.AnyAsync(n => n.UserId == ids["co1"] && n.Type == "Dispute"),
                "dispute creation and resolution persist audit logs and notifications");
        }

        // 8. Unblocked downloads, receipt confirmations, and raising a new dispute after closure
        As("owner");
        check((await client.GetAsync($"/api/owner/assets/{asset.AssetId}/documents/{assetDoc.DocumentId}/content")).StatusCode == HttpStatusCode.OK,
            "owner can download document after all disputes are resolved");

        client.DefaultRequestHeaders.Authorization = co1Auth;
        check((await client.GetAsync($"/api/beneficiary/assets/{asset.AssetId}/documents/{assetDoc.DocumentId}/content")).StatusCode == HttpStatusCode.OK,
            "co-owner 1 can download asset document after disputes close");
        check((await client.GetAsync($"/api/beneficiary/handovers/{case1}/documents/{deathDoc.DocumentId}/content")).StatusCode == HttpStatusCode.OK,
            "co-owner 1 can download handover document after disputes close");
        using (var form = new MultipartFormDataContent())
        {
            var txt = new ByteArrayContent("receipt1"u8.ToArray());
            txt.Headers.ContentType = new("text/plain");
            form.Add(txt, "File", "receipt1.txt");
            check((await client.PostAsync($"/api/beneficiary/handovers/{case1}/receipt", form)).StatusCode == HttpStatusCode.OK,
                "co-owner 1 can confirm receipt after disputes close");
        }

        var reRaise = await client.PostAsJsonAsync($"/api/beneficiary/handovers/{case1}/disputes", new { reason = "Khiếu nại mới sau khi hồ sơ trước đã đóng" });
        check(reRaise.StatusCode == HttpStatusCode.Created,
            "beneficiary can raise another dispute after previous one is Resolved/Rejected");

        // Resolve the newly raised dispute so co-owner 2 receipt confirmation also succeeds cleanly
        var newDispute = (await reRaise.Content.ReadFromJsonAsync<DisputeDto>())!;
        As("legal");
        await client.PostAsJsonAsync($"/api/legal/disputes/{newDispute.DisputeId}/resolve", new { status = "Resolved", resolution = "Đã xử lý xong" });

        client.DefaultRequestHeaders.Authorization = co2Auth;
        check((await client.GetAsync($"/api/beneficiary/assets/{asset.AssetId}/documents/{assetDoc.DocumentId}/content")).StatusCode == HttpStatusCode.OK,
            "co-owner 2 can download asset document after disputes close");
        using (var form = new MultipartFormDataContent())
        {
            var txt = new ByteArrayContent("receipt2"u8.ToArray());
            txt.Headers.ContentType = new("text/plain");
            form.Add(txt, "File", "receipt2.txt");
            check((await client.PostAsync($"/api/beneficiary/handovers/{case2}/receipt", form)).StatusCode == HttpStatusCode.OK,
                "co-owner 2 can confirm receipt after disputes close");
        }

        await app.StopAsync();
    }

    private sealed class DisputeRace(
        DbContextOptions<DigitalVaultDbContext> options,
        int beneficiaryId,
        int handoverId,
        IServiceProvider services) : SaveChangesInterceptor
    {
        private bool ran;
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken ct = default)
        {
            if (!ran)
            {
                ran = true;
                await using var other = new DigitalVaultDbContext(options);
                var settings = services.CreateAsyncScope().ServiceProvider.GetRequiredService<ISystemSettingsService>();
                var mgmt = new ManagementService(
                    new VaultRepository(other),
                    new WorkflowRepository(other),
                    services.GetRequiredService<IDocumentStore>(),
                    services.GetRequiredService<DocumentProtection>(),
                    settings);
                await mgmt.CreateDispute(beneficiaryId, handoverId, new CreateDisputeInput { Reason = "Winning race" }, ct);
            }
            return result;
        }
    }
}
