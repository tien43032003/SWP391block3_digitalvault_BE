using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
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

/// <summary>
/// HTTP-level tests for the public /api/auth endpoints: me, login, logout and register.
/// Runs the real controllers on an in-memory TestServer backed by in-memory SQLite.
/// </summary>
internal static class AuthEndpointTests
{
    private const string Password = "Registration123!";

    public static async Task Run(Action<bool, string> check)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        connection.CreateFunction("sysdatetime", () => DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fffffff"));
        var dbOptions = new DbContextOptionsBuilder<DigitalVaultDbContext>().UseSqlite(connection).Options;
        var security = new SecurityOptions { EncryptionKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)) };

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders(); builder.WebHost.UseTestServer();
        TestAuthentication.Configure(builder.Configuration);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Cors:Origins:0"] = "https://frontend.example.test" });
        builder.Services.AddControllers().AddApplicationPart(typeof(AuthController).Assembly);
        builder.Services.AddDbContext<DigitalVaultDbContext>(o => o.UseSqlite(connection));
        builder.Services.AddScoped<IVaultRepository, VaultRepository>(); builder.Services.AddScoped<IWorkflowRepository, WorkflowRepository>();
        builder.Services.AddScoped<ISystemSettingsService, SystemSettingsService>();
        builder.Services.AddScoped<IdentityService>(); builder.Services.AddScoped<VaultService>(); builder.Services.AddScoped<ManagementService>();
        builder.Services.AddScoped<OwnerAccountService>();
        builder.Services.AddScoped<IBeneficiaryService, BeneficiaryService>();
        builder.Services.AddSingleton(security);
        builder.Services.AddSingleton<DocumentProtection>(); builder.Services.AddSingleton<IDocumentStore, FakeStore>();
        builder.Services.AddSingleton<IOtpSender, FakeSender>(); builder.Services.AddSingleton<OtpService>();
        builder.Services.AddVaultJwt(builder.Configuration); builder.Services.AddGoogleEmailAuthentication(builder.Configuration);
        builder.Services.AddVaultCors(builder.Configuration); builder.Services.AddAuthorization();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddRateLimiter(o => { foreach (var policy in new[] { "login", "otp" }) o.AddPolicy(policy, _ => System.Threading.RateLimiting.RateLimitPartition.GetNoLimiter("test")); });
        await using var app = builder.Build();
        app.UseVaultErrors(); app.UseRouting(); app.UseCors("Frontend"); app.UseAuthentication(); app.UseAuthorization(); app.UseRateLimiter(); app.MapControllers();

        var ids = new Dictionary<string, int>();
        await using (var db = new DigitalVaultDbContext(dbOptions))
        {
            await db.Database.EnsureCreatedAsync();
            await DbInitializer.SeedDefaultsAsync(db);
            var ownerRole = await db.Roles.SingleOrDefaultAsync(r => r.RoleName == "Owner") ?? db.Roles.Add(new Role { RoleName = "Owner" }).Entity;
            var hash = IdentityService.HashPassword(Password);
            foreach (var name in new[] { "plain", "twofactor", "logout" })
            {
                var u = new User { FullName = name, Email = name + "@example.test", Status = "Active", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
                u.Roles.Add(ownerRole);
                u.Authentications.Add(new() { PasswordHash = hash, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
                if (name == "twofactor") u.TwoFactorAuths.Add(new() { Method = "Email", Secret = "unused-email-secret", IsEnabled = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
                db.Users.Add(u);
            }
            await db.SaveChangesAsync();
            foreach (var u in await db.Users.ToListAsync()) ids[u.FullName] = u.UserId;
        }
        await app.StartAsync();
        using var client = app.GetTestClient(); client.BaseAddress = new("https://localhost");
        var issuer = app.Services.GetRequiredService<IAccessTokenIssuer>();
        var otp = app.Services.GetRequiredService<OtpService>();

        async Task Expect(HttpResponseMessage response, HttpStatusCode status, string name)
        {
            var body = await response.Content.ReadAsStringAsync();
            if (response.StatusCode != status) throw new Exception(name + $": expected {(int)status}, received {(int)response.StatusCode}: {body}");
            check(true, name);
        }
        object Register(string email, string password = Password, string? confirm = null) =>
            new { fullName = "Endpoint Tester", email, password, confirmPassword = confirm ?? password };

        // GET /api/auth/me
        client.DefaultRequestHeaders.Authorization = null;
        await Expect(await client.GetAsync("/api/auth/me"), HttpStatusCode.Unauthorized, "auth endpoint: me without Authorization header is 401");
        client.DefaultRequestHeaders.Authorization = new("Bearer", issuer.Issue(new(ids["plain"], new[] { "Owner" })).AccessToken);
        var meResponse = await client.GetAsync("/api/auth/me");
        await Expect(meResponse, HttpStatusCode.OK, "auth endpoint: me with valid JWT is 200");
        var me = (await meResponse.Content.ReadFromJsonAsync<MeDto>())!;
        check(me.UserId == ids["plain"] && me.Email == "plain@example.test" && me.FullName == "plain" && me.Roles.SequenceEqual(new[] { "Owner" }), "auth endpoint: me returns matching email, fullName and roles");

        // POST /api/auth/login
        client.DefaultRequestHeaders.Authorization = null;
        await Expect(await client.PostAsJsonAsync("/api/auth/login", new { email = "plain@example.test", password = "Wrong-password-1!" }), HttpStatusCode.Unauthorized, "auth endpoint: login with wrong password is 401");
        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new { email = "plain@example.test", password = Password });
        await Expect(loginResponse, HttpStatusCode.OK, "auth endpoint: login with correct password and no 2FA is 200");
        var token = (await loginResponse.Content.ReadFromJsonAsync<TokenDto>())!;
        check(!string.IsNullOrEmpty(token.AccessToken) && !string.IsNullOrEmpty(token.RefreshToken) && token.UserId == ids["plain"], "auth endpoint: login token contains access and refresh token");
        var twoFactorResponse = await client.PostAsJsonAsync("/api/auth/login", new { email = "twofactor@example.test", password = Password });
        await Expect(twoFactorResponse, HttpStatusCode.Accepted, "auth endpoint: login with 2FA enabled is 202");
        var challenge = (await twoFactorResponse.Content.ReadFromJsonAsync<LoginChallengeDto>())!;
        check(!string.IsNullOrEmpty(challenge.ChallengeId) && challenge.RequiresTwoFactor, "auth endpoint: 2FA login returns challenge id");

        // POST /api/auth/logout: revokes the verified OTP session carried by the JWT
        var logoutToken = issuer.Issue(new(ids["logout"], new[] { "Owner" })).AccessToken;
        var session = new JwtSecurityTokenHandler().ReadJwtToken(logoutToken).Claims.Single(c => c.Type == "vault_session").Value;
        var otpChallenge = await otp.Request(ids["logout"], session, "logout@example.test", default);
        otp.Verify(ids["logout"], session, otpChallenge.ChallengeId, ((FakeSender)app.Services.GetRequiredService<IOtpSender>()).Code);
        otp.RequireVerified(session);
        check(true, "auth endpoint: logout session starts OTP-verified");
        client.DefaultRequestHeaders.Authorization = new("Bearer", logoutToken);
        await Expect(await client.PostAsync("/api/auth/logout", null), HttpStatusCode.NoContent, "auth endpoint: logout is 204");
        try { otp.RequireVerified(session); throw new Exception("Expected OTP grant revoked after logout"); }
        catch (WorkflowException e) { check(e.StatusCode == 403, "auth endpoint: logout revokes OTP session (RequireVerified is 403)"); }
        client.DefaultRequestHeaders.Authorization = null;
        await Expect(await client.PostAsync("/api/auth/logout", null), HttpStatusCode.Unauthorized, "auth endpoint: logout without JWT is 401");

        // POST /api/auth/register
        var registerResponse = await client.PostAsJsonAsync("/api/auth/register", Register("Fresh.User@Example.test"));
        await Expect(registerResponse, HttpStatusCode.Created, "auth endpoint: register with valid data is 201");
        var registered = (await registerResponse.Content.ReadFromJsonAsync<RegistrationDto>())!;
        check(registered.UserId > 0 && registered.Email == "fresh.user@example.test" && registered.Roles.SequenceEqual(new[] { "Owner" }), "auth endpoint: register returns normalized RegistrationDto");
        await Expect(await client.PostAsJsonAsync("/api/auth/register", Register("FRESH.USER@EXAMPLE.TEST")), HttpStatusCode.Conflict, "auth endpoint: register with duplicate email (case-insensitive) is 409");
        await Expect(await client.PostAsJsonAsync("/api/auth/register", Register("weak@example.test", "short")), HttpStatusCode.BadRequest, "auth endpoint: register with weak password is 400");
        await Expect(await client.PostAsJsonAsync("/api/auth/register", Register("mismatch@example.test", confirm: "DoesNotMatch123!")), HttpStatusCode.BadRequest, "auth endpoint: register with mismatched confirmPassword is 400");
    }
}
