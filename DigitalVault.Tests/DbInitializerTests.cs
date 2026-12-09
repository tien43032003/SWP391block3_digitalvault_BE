using DigitalVault.BLL.Services;
using DigitalVault.DAL.Context;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

internal static class DbInitializerTests
{
    public static async Task Run(Action<bool, string> check)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<DigitalVaultDbContext>().UseSqlite(connection).Options;
        await using var db = new DigitalVaultDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var missingPasswordRejected = false;
        try
        {
            await DbInitializer.SeedAsync(db, null);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("Admin:BootstrapPassword", StringComparison.Ordinal))
        {
            missingPasswordRejected = true;
        }

        check(missingPasswordRejected, "initial admin seeding requires an external bootstrap password");
        check(!await db.Roles.AnyAsync(), "missing bootstrap password does not partially seed the database");

        const string bootstrapPassword = "TestAdminPass123!";
        await DbInitializer.SeedAsync(db, bootstrapPassword);
        check(await db.AssetTypes.CountAsync() == 7, "initial seed creates the 7 default asset types");
        check(await db.SystemSettings.CountAsync() == 5, "initial seed creates the 5 default system settings");
        var admin = await db.Users.Include(u => u.Authentications).SingleAsync(u => u.Email == "admin@DigitalVault.com");
        check(IdentityService.VerifyPassword(bootstrapPassword, admin.Authentications.Single().PasswordHash),
            "initial admin password is stored as a compatible salted hash");

        await DbInitializer.SeedAsync(db, null);
        check(await db.Users.CountAsync(u => u.Email == "admin@DigitalVault.com") == 1 && await db.AssetTypes.CountAsync() == 7 && await db.SystemSettings.CountAsync() == 5,
            "existing admin, default asset types, and default system settings are idempotent on later startups");
    }
}
