using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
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

internal static class DocumentZipDeliveryTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    public static async Task Run(Action<bool, string> check)
    {
        RunPasswordZipArchiveUnitTests(check);
        await RunHttpDeliveryIntegrationTests(check);
    }

    public static string? ExtractPasswordFromBody(string body, string fileName, string zipFileName)
    {
        static bool LooksLikeGeneratedPassword(string candidate, string fileName, string zipFileName) =>
            candidate.Length >= 12
            && !string.Equals(candidate, fileName, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(candidate, zipFileName, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(candidate, "DigitalVault", StringComparison.OrdinalIgnoreCase)
            && candidate.Any(char.IsUpper)
            && candidate.Any(char.IsLower)
            && candidate.Any(char.IsDigit);

        foreach (var rawLine in body.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!rawLine.Contains("mật khẩu", StringComparison.OrdinalIgnoreCase)
                && !rawLine.Contains("password", StringComparison.OrdinalIgnoreCase))
                continue;

            var searchSegment = rawLine;
            var colonIndex = rawLine.LastIndexOf(':');
            if (colonIndex >= 0 && colonIndex + 1 < rawLine.Length)
                searchSegment = rawLine[(colonIndex + 1)..];

            foreach (Match match in Regex.Matches(searchSegment, @"[A-Za-z0-9]{12,64}"))
            {
                if (LooksLikeGeneratedPassword(match.Value, fileName, zipFileName))
                    return match.Value;
            }

            foreach (Match match in Regex.Matches(rawLine, @"[A-Za-z0-9]{12,64}"))
            {
                if (LooksLikeGeneratedPassword(match.Value, fileName, zipFileName))
                    return match.Value;
            }
        }

        foreach (Match match in Regex.Matches(body, @"\b[A-Za-z0-9]{16}\b"))
        {
            if (LooksLikeGeneratedPassword(match.Value, fileName, zipFileName))
                return match.Value;
        }

        return null;
    }

    private static void RunPasswordZipArchiveUnitTests(Action<bool, string> check)
    {
        // 1. Password entropy and uniqueness
        var generated = Enumerable.Range(0, 20).Select(_ => PasswordZipArchive.GeneratePassword()).ToArray();
        check(generated.All(p => p.Length == 16 && p.Any(char.IsUpper) && p.Any(char.IsLower) && p.Any(char.IsDigit)),
            "GeneratePassword creates 16-char password with uppercase, lowercase, and digit");
        check(generated.Distinct(StringComparer.Ordinal).Count() == generated.Length,
            "GeneratePassword produces distinct passwords across consecutive calls");

        var shortPasswordRejected = false;
        try { PasswordZipArchive.GeneratePassword(2); }
        catch (ArgumentOutOfRangeException) { shortPasswordRejected = true; }
        check(shortPasswordRejected, "GeneratePassword rejects length below 3");

        // 2. Entry filename & zip filename sanitization edge cases
        check(PasswordZipArchive.SanitizeEntryFileName("a/b\\c.txt") == "c.txt",
            "SanitizeEntryFileName strips cross-platform directory prefixes");
        check(PasswordZipArchive.SanitizeEntryFileName("../../secret.pdf") == "secret.pdf",
            "SanitizeEntryFileName prevents path traversal");
        check(PasswordZipArchive.SanitizeEntryFileName(null) == "document.bin" &&
              PasswordZipArchive.SanitizeEntryFileName("") == "document.bin" &&
              PasswordZipArchive.SanitizeEntryFileName(".") == "document.bin" &&
              PasswordZipArchive.SanitizeEntryFileName("..") == "document.bin",
            "SanitizeEntryFileName falls back to document.bin for null, empty, dot, or dotdot");
        check(PasswordZipArchive.SanitizeEntryFileName("Giấy chứng tử.pdf") == "Giấy chứng tử.pdf",
            "SanitizeEntryFileName preserves UTF-8 Vietnamese characters");
        check(PasswordZipArchive.SanitizeEntryFileName("bad\0name\r\n.txt") == "badname.txt",
            "SanitizeEntryFileName removes NUL and control characters");

        var vietZip = PasswordZipArchive.BuildZipFileName("Giấy chứng tử.pdf");
        var dZip = PasswordZipArchive.BuildZipFileName("Đơn đề nghị.docx");
        var dotfileZip = PasswordZipArchive.BuildZipFileName(".txt");
        var longZip = PasswordZipArchive.BuildZipFileName(new string('a', 300) + ".pdf");
        check(vietZip == "Giay_chung_tu.zip" && dZip == "Don_de_nghi.zip",
            "BuildZipFileName folds Vietnamese diacritics and d/D into ASCII-safe .zip names");
        check(dotfileZip == "document.zip" && PasswordZipArchive.BuildZipFileName(null) == "document.zip",
            "BuildZipFileName handles dotfiles and null filenames safely");
        check(longZip.EndsWith(".zip", StringComparison.Ordinal) && longZip.Length <= 255 && longZip.All(c => c < 128),
            "BuildZipFileName bounds output length to <= 255 ASCII characters");

        // 3. Round-trip payloads (text, PNG binary, PDF binary, empty, 1-byte, 50KB)
        var pngPayload = new byte[512];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(pngPayload, 0);
        RandomNumberGenerator.Fill(pngPayload.AsSpan(8));

        var pdfHeader = "%PDF-1.7\n"u8.ToArray();
        var pdfPayload = new byte[1024];
        pdfHeader.CopyTo(pdfPayload, 0);
        RandomNumberGenerator.Fill(pdfPayload.AsSpan(pdfHeader.Length));

        var largePayload = new byte[50 * 1024];
        for (var i = 0; i < largePayload.Length; i++)
            largePayload[i] = i % 3 == 0 ? (byte)(i & 0xFF) : (byte)((i * 31) ^ 0xA5);

        var payloads = new (string Name, string EntryName, byte[] Data)[]
        {
            ("text", "thông-tin.txt", "Nội dung tiếng Việt bảo mật 2026"u8.ToArray()),
            ("png", "anh-giay-to.png", pngPayload),
            ("pdf", "Giấy chứng tử.pdf", pdfPayload),
            ("empty", "empty.bin", Array.Empty<byte>()),
            ("single-byte", "tiny.bin", [0x42]),
            ("multi-kb", "large-50kb.dat", largePayload)
        };

        foreach (var (label, entryName, data) in payloads)
        {
            var pwd = PasswordZipArchive.GeneratePassword();
            var zip = PasswordZipArchive.Create(entryName, data, pwd);
            var extracted = PasswordZipArchive.ExtractSingle(zip, pwd);
            check(extracted.SequenceEqual(data), $"PasswordZipArchive round-trips {label} payload byte-for-byte");
        }

        // 4. Wrong password, empty password, and corrupt archive rejection
        var sampleData = "Secret ZipCrypto content"u8.ToArray();
        var samplePwd = PasswordZipArchive.GeneratePassword();
        var sampleZip = PasswordZipArchive.Create("sample.txt", sampleData, samplePwd);

        var emptyCreateRejected = false;
        try { PasswordZipArchive.Create("sample.txt", sampleData, ""); }
        catch (ArgumentException) { emptyCreateRejected = true; }
        check(emptyCreateRejected, "PasswordZipArchive.Create rejects empty password");

        var wrongPwdRejected = false;
        try { PasswordZipArchive.ExtractSingle(sampleZip, samplePwd + "X"); }
        catch (InvalidDataException) { wrongPwdRejected = true; }
        check(wrongPwdRejected, "PasswordZipArchive.ExtractSingle rejects wrong password");

        var emptyPwdRejected = false;
        try { PasswordZipArchive.ExtractSingle(sampleZip, ""); }
        catch (InvalidDataException) { emptyPwdRejected = true; }
        check(emptyPwdRejected, "PasswordZipArchive.ExtractSingle rejects empty password");

        var tamperedZip = sampleZip.ToArray();
        tamperedZip[45] ^= 0xFF;
        var tamperedRejected = false;
        try { PasswordZipArchive.ExtractSingle(tamperedZip, samplePwd); }
        catch (InvalidDataException) { tamperedRejected = true; }
        check(tamperedRejected, "PasswordZipArchive.ExtractSingle rejects tampered archive");

        // 5. Independent System.IO.Compression.ZipArchive container inspection
        var containerPwd = PasswordZipArchive.GeneratePassword();
        var containerZip = PasswordZipArchive.Create("folder/Sổ đỏ.pdf", largePayload, containerPwd);
        using (var ms = new MemoryStream(containerZip, writable: false))
        using (var zipArchive = new ZipArchive(ms, ZipArchiveMode.Read))
        {
            var entry = zipArchive.Entries.Single();
            var expectedCrc = IndependentPkwareZip.ComputeCrc32(largePayload);
            check(entry.FullName == "Sổ đỏ.pdf" &&
                  entry.IsEncrypted &&
                  entry.LastWriteTime.Year >= 1980 && entry.LastWriteTime.Year <= 2107 &&
                  entry.Length == largePayload.Length &&
                  entry.CompressedLength > 12 &&
                  entry.Crc32 == expectedCrc,
                "System.IO.Compression.ZipArchive inspects entry name, IsEncrypted, DOS timestamp, CRC32, and lengths");

            var readEncryptedFailed = false;
            try
            {
                using var stream = entry.Open();
                using var outMs = new MemoryStream();
                stream.CopyTo(outMs);
                if (!outMs.ToArray().SequenceEqual(largePayload))
                    readEncryptedFailed = true;
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
            {
                readEncryptedFailed = true;
            }
            check(readEncryptedFailed, "ZipArchive cannot extract plaintext from encrypted entry without password");
        }

        // 6. Independent PKWARE ZipCrypto APPNOTE.TXT §6.1 two-way interoperability & reference vector check
        const string refPass = "TestPass123!";
        var refPlain = "PKWARE ZipCrypto reference payload — DigitalVault"u8.ToArray();
        var refZip = IndependentPkwareZip.CreateStandardZip("ref.txt", refPlain, refPass, utf8Flag: false);
        var extractedFromRef = PasswordZipArchive.ExtractSingle(refZip, refPass);
        check(extractedFromRef.SequenceEqual(refPlain),
            "PasswordZipArchive.ExtractSingle decrypts independently constructed PKWARE ZipCrypto archive");

        var appArchive = PasswordZipArchive.Create("Giấy tờ.txt", refPlain, refPass);
        var (parsedName, parsedBytes) = IndependentPkwareZip.ExtractStandardZip(appArchive, refPass);
        check(parsedName == "Giấy tờ.txt" && parsedBytes.SequenceEqual(refPlain),
            "independent PKWARE ZipCrypto reader decrypts PasswordZipArchive output byte-for-byte");

        // Verify deterministic PKWARE APPNOTE.TXT §6.1 cipher stream vector and Python-zipfile-verified reference archive
        var vectorCipher = IndependentPkwareZip.EncryptBlock("password", [0x01, 0x02, 0x03, 0x04, 0xAA]);
        byte[] expectedVector = [0xEF, 0x3A, 0x38, 0x63, 0x0A];
        check(vectorCipher.SequenceEqual(expectedVector),
            "PKWARE ZipCrypto key schedule matches deterministic APPNOTE.TXT 6.1 cipher vector");

        const string pythonZipfileVerifiedRefB64 =
            "UEsDBBQAAQgIAAAAIVRyw36wJQAAABcAAAAJAAAAaGVsbG8udHh0mMxiV17XA+9HBYQ005mqFt9zTmEx0TtLj8/lUsV3DYh+zRwpdlBLAQIUABQAAQgIAAAAIVRyw36wJQAAABcAAAAJAAAAAAAAAAAAAAAAAAAAAABoZWxsby50eHRQSwUGAAAAAAEAAQA3AAAATAAAAAAA";
        var refExtracted = PasswordZipArchive.ExtractSingle(Convert.FromBase64String(pythonZipfileVerifiedRefB64), "RefPass99");
        check(Encoding.UTF8.GetString(refExtracted) == "Hello PKWARE ZipCrypto!",
            "PasswordZipArchive.ExtractSingle extracts standard Python-zipfile-verified PKWARE ZipCrypto archive");
    }

    private static async Task RunHttpDeliveryIntegrationTests(Action<bool, string> check)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        connection.CreateFunction("sysdatetime", () => DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fffffff"));
        var dbOptions = new DbContextOptionsBuilder<DigitalVaultDbContext>().UseSqlite(connection).Options;

        using var ownerKey = RSA.Create(2048);
        var certReq = new CertificateRequest("CN=Zip Delivery Test", ownerKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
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
        builder.Services.AddControllers().AddApplicationPart(typeof(OwnerController).Assembly);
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
            foreach (var (key, fullName, email, role) in new[]
            {
                ("owner", "Chủ Sở Hữu", "owner@example.test", "Owner"),
                ("otherOwner", "Chủ Khác", "other-owner@example.test", "Owner"),
                ("noEmailOwner", "Chủ Thiếu Email", "temp-noemail@example.test", "Owner"),
                ("executor", "Người Thi Hành", "executor@example.test", "Executor"),
                ("otherExecutor", "Người Thi Hành Khác", "other-executor@example.test", "Executor"),
                ("legal", "Thẩm Định Viên", "legal@example.test", "LegalVerifier"),
                ("otherLegal", "Thẩm Định Viên Khác", "other-legal@example.test", "LegalVerifier"),
                ("recipient", "Người Thụ Hưởng", "recipient@example.test", "Beneficiary"),
                ("otherBeneficiary", "Người Thụ Hưởng Khác", "other-beneficiary@example.test", "Beneficiary")
            })
            {
                var u = new User
                {
                    FullName = fullName,
                    Email = email,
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
                await db.SaveChangesAsync();
                ids[key] = u.UserId;
            }
        }

        await app.StartAsync();
        security.SignerCertificates[ids["owner"]] = cert.ExportCertificatePem();
        security.SignerCertificates[ids["noEmailOwner"]] = cert.ExportCertificatePem();

        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://localhost");
        var issuer = app.Services.GetRequiredService<IAccessTokenIssuer>();

        System.Net.Http.Headers.AuthenticationHeaderValue IssueAuth(string key) =>
            new("Bearer", issuer.Issue(new(ids[key], Array.Empty<string>())).AccessToken);
        void As(string key) => client.DefaultRequestHeaders.Authorization = IssueAuth(key);

        // Setup owner vault, asset, signed asset document (Vietnamese PNG filename), and a separate revoked asset document
        As("owner");
        var vault = (await (await client.PostAsJsonAsync("/api/owner/vaults", new { name = "Kho Giấy Tờ" })).Content.ReadFromJsonAsync<VaultDto>())!;
        var asset = (await (await client.PostAsJsonAsync("/api/owner/assets", new { vaultId = vault.VaultId, name = "Sổ đỏ", type = "SafeCode" })).Content.ReadFromJsonAsync<AssetDto>())!;
        await client.PostAsJsonAsync($"/api/owner/assets/{asset.AssetId}/beneficiaries", new { email = "recipient@example.test", relationship = "Child" });

        const string assetSecretMarker = "SECRET-ASSET-CONTENT-2026";
        var assetBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }
            .Concat(Encoding.UTF8.GetBytes(assetSecretMarker + "-Giấy tờ tài sản"))
            .ToArray();
        DocumentDto assetDoc;
        using (var form = new MultipartFormDataContent())
        {
            var file = new ByteArrayContent(assetBytes);
            file.Headers.ContentType = new("image/png");
            form.Add(file, "File", "Sổ đỏ tài sản.png");
            form.Add(new ByteArrayContent(ownerKey.SignData(assetBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)), "Signature", "asset.sig");
            var uploadRes = await client.PostAsync($"/api/owner/assets/{asset.AssetId}/documents", form);
            check(uploadRes.StatusCode == HttpStatusCode.OK, "zip delivery fixture uploads signed asset document");
            assetDoc = (await uploadRes.Content.ReadFromJsonAsync<DocumentDto>())!;
        }

        // Separate vault/asset with a revoked document (for 404 test)
        var revokeVault = (await (await client.PostAsJsonAsync("/api/owner/vaults", new { name = "Kho Thu Hồi" })).Content.ReadFromJsonAsync<VaultDto>())!;
        var revokeAsset = (await (await client.PostAsJsonAsync("/api/owner/assets", new { vaultId = revokeVault.VaultId, name = "Tài sản thu hồi", type = "Will" })).Content.ReadFromJsonAsync<AssetDto>())!;
        DocumentDto revokedDoc;
        using (var form = new MultipartFormDataContent())
        {
            var content = new ByteArrayContent("revoked secret doc"u8.ToArray());
            content.Headers.ContentType = new("text/plain");
            form.Add(content, "File", "revoked.txt");
            revokedDoc = (await (await client.PostAsync($"/api/owner/assets/{revokeAsset.AssetId}/documents", form)).Content.ReadFromJsonAsync<DocumentDto>())!;
        }
        await client.PostAsJsonAsync($"/api/owner/assets/{revokeAsset.AssetId}/documents/{revokedDoc.DocumentId}/revoke", new { });

        // Separate vault/asset/document for noEmailOwner (for 400 missing/invalid email test)
        As("noEmailOwner");
        var noEmailVault = (await (await client.PostAsJsonAsync("/api/owner/vaults", new { name = "Kho Thiếu Email" })).Content.ReadFromJsonAsync<VaultDto>())!;
        var noEmailAsset = (await (await client.PostAsJsonAsync("/api/owner/assets", new { vaultId = noEmailVault.VaultId, name = "Tài sản thiếu email", type = "Will" })).Content.ReadFromJsonAsync<AssetDto>())!;
        DocumentDto noEmailDoc;
        using (var form = new MultipartFormDataContent())
        {
            var content = new ByteArrayContent("no email owner doc"u8.ToArray());
            content.Headers.ContentType = new("text/plain");
            form.Add(content, "File", "no-email.txt");
            noEmailDoc = (await (await client.PostAsync($"/api/owner/assets/{noEmailAsset.AssetId}/documents", form)).Content.ReadFromJsonAsync<DocumentDto>())!;
        }

        // Complete handover workflow for Executor, Legal, and Beneficiary tests
        As("owner");
        await client.PutAsJsonAsync($"/api/owner/vaults/{vault.VaultId}/executor", new { executorId = ids["executor"] });
        var handover = (await (await client.PostAsJsonAsync($"/api/owner/vaults/{vault.VaultId}/handovers", new { })).Content.ReadFromJsonAsync<HandoverDto>())!;

        As("executor");
        await client.PostAsync($"/api/executor/handovers/{handover.RequestId}/accept", null);
        const string deathSecretMarker = "SECRET-DEATH-CERT-2026";
        var deathBytes = Encoding.UTF8.GetBytes("%PDF-1.7\n" + deathSecretMarker + "\nGiấy chứng tử hợp lệ")
            .Concat(new byte[] { 0x00, 0xFF, 0x10, 0x20 })
            .ToArray();
        DocumentDto deathDoc;
        using (var form = new MultipartFormDataContent())
        {
            var pdf = new ByteArrayContent(deathBytes);
            pdf.Headers.ContentType = new("application/pdf");
            form.Add(pdf, "File", "Giấy chứng tử.pdf");
            deathDoc = (await (await client.PostAsync($"/api/executor/handovers/{handover.RequestId}/death-certificate", form)).Content.ReadFromJsonAsync<DocumentDto>())!;
        }

        using (var form = new MultipartFormDataContent())
        {
            form.Add(new StringContent(ids["legal"].ToString()), "VerifierId");
            var pdf = new ByteArrayContent("%PDF-1.7 legal evidence"u8.ToArray());
            pdf.Headers.ContentType = new("application/pdf");
            form.Add(pdf, "Evidence", "evidence.pdf");
            await client.PostAsync($"/api/executor/handovers/{handover.RequestId}/legal-verifications", form);
        }

        As("legal");
        using (var form = new MultipartFormDataContent())
        {
            var txt = new ByteArrayContent("legal approval"u8.ToArray());
            txt.Headers.ContentType = new("text/plain");
            form.Add(txt, "File", "approve.txt");
            form.Add(new StringContent("Hợp lệ"), "Comment");
            await client.PostAsync($"/api/legal/handovers/{handover.RequestId}/approve", form);
        }

        As("executor");
        await client.PostAsJsonAsync($"/api/executor/handovers/{handover.RequestId}/start", new { });
        using (var form = new MultipartFormDataContent())
        {
            var txt = new ByteArrayContent("handover complete"u8.ToArray());
            txt.Headers.ContentType = new("text/plain");
            form.Add(txt, "File", "complete.txt");
            await client.PostAsync($"/api/executor/handovers/{handover.RequestId}/complete", form);
        }

        int caseId;
        await using (var db = new DigitalVaultDbContext(dbOptions))
            caseId = (await db.HandoverCases.SingleAsync(c => c.RequestId == handover.RequestId)).HandoverId;

        // Beneficiary OTP setup (keep unverified token separately for 403 check)
        var unverifiedRecipientAuth = IssueAuth("recipient");
        As("recipient");
        var otpChallenge = (await (await client.PostAsJsonAsync("/api/beneficiary/otp/request", new { })).Content.ReadFromJsonAsync<OtpChallenge>())!;
        var otpCode = sender.Code;
        await client.PostAsJsonAsync("/api/beneficiary/otp/verify", new { challengeId = otpChallenge.ChallengeId, code = otpCode });
        var verifiedRecipientAuth = client.DefaultRequestHeaders.Authorization!;

        As("otherBeneficiary");
        var otherOtp = (await (await client.PostAsJsonAsync("/api/beneficiary/otp/request", new { })).Content.ReadFromJsonAsync<OtpChallenge>())!;
        var otherOtpCode = sender.Code;
        await client.PostAsJsonAsync("/api/beneficiary/otp/verify", new { challengeId = otherOtp.ChallengeId, code = otherOtpCode });
        var verifiedOtherBeneficiaryAuth = client.DefaultRequestHeaders.Authorization!;

        async Task VerifyDeliveryEndpoint(
            string label,
            System.Net.Http.Headers.AuthenticationHeaderValue auth,
            string url,
            int actorUserId,
            string expectedEmail,
            string expectedEntryName,
            byte[] expectedBytes,
            string forbiddenMarker,
            bool? expectedSignatureValid = null)
        {
            client.DefaultRequestHeaders.Authorization = auth;
            var sentBefore = sender.SentAttachments.Count;
            int auditBefore;
            await using (var db = new DigitalVaultDbContext(dbOptions))
                auditBefore = await db.AuditLogs.CountAsync(a => a.Action == "DownloadDocument" && a.UserId == actorUserId);

            var response = await client.GetAsync(url);
            var rawBody = await response.Content.ReadAsStringAsync();

            check(response.StatusCode == HttpStatusCode.OK, $"{label}: returns 200 OK");
            check(response.Content.Headers.ContentType?.MediaType == "application/json", $"{label}: returns application/json");
            check(response.Headers.CacheControl?.NoStore == true, $"{label}: sets Cache-Control: no-store");
            check(!response.Content.Headers.Contains("Content-Disposition") && response.Content.Headers.ContentDisposition is null,
                $"{label}: omits Content-Disposition attachment header");
            check(!rawBody.Contains(forbiddenMarker, StringComparison.Ordinal),
                $"{label}: HTTP body does not expose raw plaintext document content");

            var dto = JsonSerializer.Deserialize<DocumentDeliveryDto>(rawBody, WebJson)!;
            check(!string.IsNullOrWhiteSpace(dto.Message) &&
                  dto.FileName == expectedEntryName &&
                  dto.ZipFileName.EndsWith(".zip", StringComparison.Ordinal) &&
                  dto.ZipFileName.All(c => c < 128) &&
                  dto.SentTo.Contains('@') &&
                  dto.SentTo.Contains('*') &&
                  !string.Equals(dto.SentTo, expectedEmail, StringComparison.OrdinalIgnoreCase),
                $"{label}: returns DocumentDeliveryDto with sanitized names and masked email");

            if (expectedSignatureValid.HasValue)
                check(dto.SignatureValid == expectedSignatureValid, $"{label}: preserves SignatureValid={expectedSignatureValid}");

            check(sender.SentAttachments.Count == sentBefore + 1, $"{label}: sends exactly 1 email attachment");
            var sent = sender.SentAttachments[^1];
            check(string.Equals(sent.Email, expectedEmail, StringComparison.OrdinalIgnoreCase) &&
                  sent.Attachment.ContentType == "application/zip" &&
                  sent.Attachment.FileName == dto.ZipFileName &&
                  sent.Attachment.FileName.EndsWith(".zip", StringComparison.Ordinal),
                $"{label}: sends application/zip attachment to caller email");

            var zipPwd = ExtractPasswordFromBody(sent.Body, dto.FileName, dto.ZipFileName);
            check(!string.IsNullOrEmpty(zipPwd) && !rawBody.Contains(zipPwd, StringComparison.Ordinal),
                $"{label}: includes extraction password in email body and omits it from HTTP response");

            var extracted = PasswordZipArchive.ExtractSingle(sent.Attachment.Content, zipPwd!);
            check(extracted.SequenceEqual(expectedBytes),
                $"{label}: attached .zip extracts byte-for-byte identical original content");

            var wrongRejected = false;
            try { PasswordZipArchive.ExtractSingle(sent.Attachment.Content, zipPwd + "Wrong"); }
            catch (InvalidDataException) { wrongRejected = true; }
            check(wrongRejected, $"{label}: attached .zip rejects wrong extraction password");

            using (var ms = new MemoryStream(sent.Attachment.Content, writable: false))
            using (var archive = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                check(archive.Entries.Count == 1 && archive.Entries[0].FullName == expectedEntryName,
                    $"{label}: attached .zip preserves entry filename inside archive");
            }

            await using (var db = new DigitalVaultDbContext(dbOptions))
            {
                var auditAfter = await db.AuditLogs.CountAsync(a => a.Action == "DownloadDocument" && a.UserId == actorUserId);
                check(auditAfter == auditBefore + 1, $"{label}: writes 1 DownloadDocument audit log after delivery");
            }
        }

        // Verify ALL 5 active download endpoints
        await VerifyDeliveryEndpoint(
            "owner asset document",
            IssueAuth("owner"),
            $"/api/owner/assets/{asset.AssetId}/documents/{assetDoc.DocumentId}/content",
            ids["owner"],
            "owner@example.test",
            "Sổ đỏ tài sản.png",
            assetBytes,
            assetSecretMarker,
            expectedSignatureValid: true);

        await VerifyDeliveryEndpoint(
            "executor handover document",
            IssueAuth("executor"),
            $"/api/executor/handovers/{handover.RequestId}/documents/{deathDoc.DocumentId}/content",
            ids["executor"],
            "executor@example.test",
            "Giấy chứng tử.pdf",
            deathBytes,
            deathSecretMarker);

        await VerifyDeliveryEndpoint(
            "legal handover document",
            IssueAuth("legal"),
            $"/api/legal/handovers/{handover.RequestId}/documents/{deathDoc.DocumentId}/content",
            ids["legal"],
            "legal@example.test",
            "Giấy chứng tử.pdf",
            deathBytes,
            deathSecretMarker);

        await VerifyDeliveryEndpoint(
            "beneficiary asset document",
            verifiedRecipientAuth,
            $"/api/beneficiary/assets/{asset.AssetId}/documents/{assetDoc.DocumentId}/content",
            ids["recipient"],
            "recipient@example.test",
            "Sổ đỏ tài sản.png",
            assetBytes,
            assetSecretMarker);

        await VerifyDeliveryEndpoint(
            "beneficiary handover document",
            verifiedRecipientAuth,
            $"/api/beneficiary/handovers/{caseId}/documents/{deathDoc.DocumentId}/content",
            ids["recipient"],
            "recipient@example.test",
            "Giấy chứng tử.pdf",
            deathBytes,
            deathSecretMarker);

        // Verify SendEmailWithAttachment did not overwrite FakeSender.Code
        check(sender.Code == otherOtpCode, "SendEmailWithAttachment preserves FakeSender.Code for OTP checks");

        // Helper for negative checks (exact status + 0 emails sent)
        async Task ExpectBlockedNoEmail(
            string label,
            System.Net.Http.Headers.AuthenticationHeaderValue? auth,
            string url,
            HttpStatusCode expectedStatus)
        {
            client.DefaultRequestHeaders.Authorization = auth;
            var sentBefore = sender.SentAttachments.Count;
            var res = await client.GetAsync(url);
            check(res.StatusCode == expectedStatus, $"{label}: returns {(int)expectedStatus}");
            check(sender.SentAttachments.Count == sentBefore, $"{label}: sends 0 emails");
        }

        // Unauthenticated (401) on all 5 endpoints
        foreach (var (name, url) in new[]
        {
            ("unauthenticated owner", $"/api/owner/assets/{asset.AssetId}/documents/{assetDoc.DocumentId}/content"),
            ("unauthenticated executor", $"/api/executor/handovers/{handover.RequestId}/documents/{deathDoc.DocumentId}/content"),
            ("unauthenticated legal", $"/api/legal/handovers/{handover.RequestId}/documents/{deathDoc.DocumentId}/content"),
            ("unauthenticated beneficiary asset", $"/api/beneficiary/assets/{asset.AssetId}/documents/{assetDoc.DocumentId}/content"),
            ("unauthenticated beneficiary handover", $"/api/beneficiary/handovers/{caseId}/documents/{deathDoc.DocumentId}/content")
        })
        {
            await ExpectBlockedNoEmail(name, null, url, HttpStatusCode.Unauthorized);
        }

        // Access control & document state blocks
        await ExpectBlockedNoEmail("wrong owner", IssueAuth("otherOwner"),
            $"/api/owner/assets/{asset.AssetId}/documents/{assetDoc.DocumentId}/content", HttpStatusCode.NotFound);
        await ExpectBlockedNoEmail("unassigned executor", IssueAuth("otherExecutor"),
            $"/api/executor/handovers/{handover.RequestId}/documents/{deathDoc.DocumentId}/content", HttpStatusCode.NotFound);
        await ExpectBlockedNoEmail("unassigned legal verifier", IssueAuth("otherLegal"),
            $"/api/legal/handovers/{handover.RequestId}/documents/{deathDoc.DocumentId}/content", HttpStatusCode.NotFound);
        await ExpectBlockedNoEmail("sealed legal asset document", IssueAuth("legal"),
            $"/api/legal/handovers/{handover.RequestId}/asset-documents/{assetDoc.DocumentId}/content", HttpStatusCode.Forbidden);
        await ExpectBlockedNoEmail("beneficiary asset without OTP", unverifiedRecipientAuth,
            $"/api/beneficiary/assets/{asset.AssetId}/documents/{assetDoc.DocumentId}/content", HttpStatusCode.Forbidden);
        await ExpectBlockedNoEmail("beneficiary handover without OTP", unverifiedRecipientAuth,
            $"/api/beneficiary/handovers/{caseId}/documents/{deathDoc.DocumentId}/content", HttpStatusCode.Forbidden);
        await ExpectBlockedNoEmail("wrong beneficiary asset", verifiedOtherBeneficiaryAuth,
            $"/api/beneficiary/assets/{asset.AssetId}/documents/{assetDoc.DocumentId}/content", HttpStatusCode.NotFound);
        await ExpectBlockedNoEmail("wrong beneficiary handover", verifiedOtherBeneficiaryAuth,
            $"/api/beneficiary/handovers/{caseId}/documents/{deathDoc.DocumentId}/content", HttpStatusCode.NotFound);
        await ExpectBlockedNoEmail("revoked asset document", IssueAuth("owner"),
            $"/api/owner/assets/{revokeAsset.AssetId}/documents/{revokedDoc.DocumentId}/content", HttpStatusCode.NotFound);

        // User with missing / invalid email -> 400 BadRequest, 0 emails, 0 audit logs
        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            var u = await db.Users.SingleAsync(x => x.UserId == ids["noEmailOwner"]);
            u.Email = "";
            await db.SaveChangesAsync();
        }
        int noEmailAuditBefore;
        await using (var db = new DigitalVaultDbContext(dbOptions))
            noEmailAuditBefore = await db.AuditLogs.CountAsync(a => a.Action == "DownloadDocument" && a.UserId == ids["noEmailOwner"]);

        await ExpectBlockedNoEmail("owner with empty email", IssueAuth("noEmailOwner"),
            $"/api/owner/assets/{noEmailAsset.AssetId}/documents/{noEmailDoc.DocumentId}/content", HttpStatusCode.BadRequest);

        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            var u = await db.Users.SingleAsync(x => x.UserId == ids["noEmailOwner"]);
            u.Email = "not-a-valid-email";
            await db.SaveChangesAsync();
        }
        await ExpectBlockedNoEmail("owner with invalid email", IssueAuth("noEmailOwner"),
            $"/api/owner/assets/{noEmailAsset.AssetId}/documents/{noEmailDoc.DocumentId}/content", HttpStatusCode.BadRequest);

        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            var noEmailAuditAfter = await db.AuditLogs.CountAsync(a => a.Action == "DownloadDocument" && a.UserId == ids["noEmailOwner"]);
            check(noEmailAuditAfter == noEmailAuditBefore, "invalid user email writes 0 DownloadDocument audit logs");
        }

        // SMTP delivery failure (503) -> 503 returned and 0 DownloadDocument audit logs written
        int smtpFailAuditBefore;
        await using (var db = new DigitalVaultDbContext(dbOptions))
            smtpFailAuditBefore = await db.AuditLogs.CountAsync(a => a.Action == "DownloadDocument");

        sender.Fail = true;
        try
        {
            await ExpectBlockedNoEmail("smtp failure during owner delivery", IssueAuth("owner"),
                $"/api/owner/assets/{asset.AssetId}/documents/{assetDoc.DocumentId}/content", HttpStatusCode.ServiceUnavailable);
            await ExpectBlockedNoEmail("smtp failure during executor delivery", IssueAuth("executor"),
                $"/api/executor/handovers/{handover.RequestId}/documents/{deathDoc.DocumentId}/content", HttpStatusCode.ServiceUnavailable);
        }
        finally
        {
            sender.Fail = false;
        }

        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            var smtpFailAuditAfter = await db.AuditLogs.CountAsync(a => a.Action == "DownloadDocument");
            check(smtpFailAuditAfter == smtpFailAuditBefore, "SMTP delivery failure writes 0 DownloadDocument audit logs");
        }

        // Open dispute -> 409 Conflict and 0 emails sent
        client.DefaultRequestHeaders.Authorization = verifiedRecipientAuth;
        var disputeRes = await client.PostAsJsonAsync($"/api/beneficiary/handovers/{caseId}/disputes", new { reason = "Kiểm tra chặn tải khiếu nại" });
        check(disputeRes.StatusCode == HttpStatusCode.Created, "zip delivery suite raises open dispute for 409 check");

        await ExpectBlockedNoEmail("open dispute blocks owner delivery", IssueAuth("owner"),
            $"/api/owner/assets/{asset.AssetId}/documents/{assetDoc.DocumentId}/content", HttpStatusCode.Conflict);
        await ExpectBlockedNoEmail("open dispute blocks beneficiary asset delivery", verifiedRecipientAuth,
            $"/api/beneficiary/assets/{asset.AssetId}/documents/{assetDoc.DocumentId}/content", HttpStatusCode.Conflict);
        await ExpectBlockedNoEmail("open dispute blocks beneficiary handover delivery", verifiedRecipientAuth,
            $"/api/beneficiary/handovers/{caseId}/documents/{deathDoc.DocumentId}/content", HttpStatusCode.Conflict);

        await app.StopAsync();
    }

    private static class IndependentPkwareZip
    {
        private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(i =>
        {
            var c = (uint)i;
            for (var k = 0; k < 8; k++)
                c = (c & 1u) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            return c;
        }).ToArray();

        public static uint ComputeCrc32(ReadOnlySpan<byte> data)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var b in data)
                crc = (crc >> 8) ^ CrcTable[(crc ^ b) & 0xFFu];
            return ~crc;
        }

        public static byte[] EncryptBlock(string password, ReadOnlySpan<byte> plain)
        {
            var state = new CipherState(Encoding.UTF8.GetBytes(password));
            var result = new byte[plain.Length];
            for (var i = 0; i < plain.Length; i++)
                result[i] = state.Encrypt(plain[i]);
            return result;
        }

        public static byte[] CreateStandardZip(string fileName, byte[] content, string password, bool utf8Flag)
        {
            var nameBytes = Encoding.UTF8.GetBytes(fileName);
            var crc = ComputeCrc32(content);
            byte[] compressed;
            using (var ms = new MemoryStream())
            {
                using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                    ds.Write(content, 0, content.Length);
                compressed = ms.ToArray();
            }

            var header = new byte[12];
            for (var i = 0; i < 11; i++) header[i] = (byte)(i * 17 + 5);
            header[11] = (byte)(crc >> 24);

            var state = new CipherState(Encoding.UTF8.GetBytes(password));
            var encrypted = new byte[12 + compressed.Length];
            for (var i = 0; i < 12; i++) encrypted[i] = state.Encrypt(header[i]);
            for (var i = 0; i < compressed.Length; i++) encrypted[12 + i] = state.Encrypt(compressed[i]);

            ushort flags = utf8Flag ? (ushort)0x0801 : (ushort)0x0001;
            const ushort dosTime = 0x0000;
            const ushort dosDate = 0x5421; // 2022-01-01

            using var archive = new MemoryStream();
            using var bw = new BinaryWriter(archive, Encoding.UTF8, leaveOpen: true);

            // Local file header
            bw.Write(0x04034B50u);
            bw.Write((ushort)20);
            bw.Write(flags);
            bw.Write((ushort)8);
            bw.Write(dosTime);
            bw.Write(dosDate);
            bw.Write(crc);
            bw.Write((uint)encrypted.Length);
            bw.Write((uint)content.Length);
            bw.Write((ushort)nameBytes.Length);
            bw.Write((ushort)0);
            bw.Write(nameBytes);
            bw.Write(encrypted);

            var cdOffset = (uint)archive.Position;
            bw.Write(0x02014B50u);
            bw.Write((ushort)20);
            bw.Write((ushort)20);
            bw.Write(flags);
            bw.Write((ushort)8);
            bw.Write(dosTime);
            bw.Write(dosDate);
            bw.Write(crc);
            bw.Write((uint)encrypted.Length);
            bw.Write((uint)content.Length);
            bw.Write((ushort)nameBytes.Length);
            bw.Write((ushort)0);
            bw.Write((ushort)0);
            bw.Write((ushort)0);
            bw.Write((ushort)0);
            bw.Write(0u);
            bw.Write(0u);
            bw.Write(nameBytes);

            var cdSize = (uint)(archive.Position - cdOffset);
            bw.Write(0x06054B50u);
            bw.Write((ushort)0);
            bw.Write((ushort)0);
            bw.Write((ushort)1);
            bw.Write((ushort)1);
            bw.Write(cdSize);
            bw.Write(cdOffset);
            bw.Write((ushort)0);

            bw.Flush();
            return archive.ToArray();
        }

        public static (string EntryName, byte[] Content) ExtractStandardZip(byte[] zipBytes, string password)
        {
            var span = zipBytes.AsSpan();
            if (BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(0, 4)) != 0x04034B50u)
                throw new InvalidDataException("Invalid LFH signature.");

            var crc = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(14, 4));
            var compSize = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(18, 4));
            var uncompSize = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(22, 4));
            var nameLen = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(26, 2));
            var extraLen = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(28, 2));
            var entryName = Encoding.UTF8.GetString(span.Slice(30, nameLen));

            var dataStart = 30 + nameLen + extraLen;
            var payload = span.Slice(dataStart, (int)compSize);

            var state = new CipherState(Encoding.UTF8.GetBytes(password));
            var header = new byte[12];
            for (var i = 0; i < 12; i++) header[i] = state.Decrypt(payload[i]);
            if (header[11] != (byte)(crc >> 24))
                throw new InvalidDataException("PKWARE check byte mismatch.");

            var deflateBytes = new byte[payload.Length - 12];
            for (var i = 0; i < deflateBytes.Length; i++)
                deflateBytes[i] = state.Decrypt(payload[12 + i]);

            using var input = new MemoryStream(deflateBytes, writable: false);
            using var ds = new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream((int)uncompSize);
            ds.CopyTo(output);
            var plain = output.ToArray();
            if (ComputeCrc32(plain) != crc)
                throw new InvalidDataException("CRC mismatch.");
            return (entryName, plain);
        }

        private struct CipherState
        {
            private uint k0;
            private uint k1;
            private uint k2;

            public CipherState(ReadOnlySpan<byte> pwd)
            {
                k0 = 0x12345678u;
                k1 = 0x23456789u;
                k2 = 0x34567890u;
                foreach (var b in pwd) Update(b);
            }

            public byte Encrypt(byte p)
            {
                var c = (byte)(p ^ StreamByte());
                Update(p);
                return c;
            }

            public byte Decrypt(byte c)
            {
                var p = (byte)(c ^ StreamByte());
                Update(p);
                return p;
            }

            private byte StreamByte()
            {
                var t = (k2 & 0xFFFFu) | 2u;
                return (byte)(((t * (t ^ 1u)) >> 8) & 0xFFu);
            }

            private void Update(byte b)
            {
                k0 = (k0 >> 8) ^ CrcTable[(k0 ^ b) & 0xFFu];
                k1 = (k1 + (k0 & 0xFFu)) * 134775813u + 1u;
                k2 = (k2 >> 8) ^ CrcTable[(k2 ^ (byte)(k1 >> 24)) & 0xFFu];
            }
        }
    }
}
