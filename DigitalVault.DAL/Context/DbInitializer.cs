using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Context;

public static class DbInitializer
{
    public static async Task SeedAsync(DigitalVaultDbContext db, string? adminBootstrapPassword)
    {
        const string adminEmail = "admin@DigitalVault.com";
        var adminExists = await db.Users.AnyAsync(u => u.Email == adminEmail);
        if (!adminExists && (string.IsNullOrWhiteSpace(adminBootstrapPassword) || adminBootstrapPassword.Length < 12))
        {
            throw new InvalidOperationException(
                "Configure Admin:BootstrapPassword with at least 12 characters before seeding the initial admin account.");
        }

        // 1. Khởi tạo danh sách Roles mặc định hệ thống nếu chưa có
        string[] defaultRoles = ["Admin", "Owner", "Executor", "Beneficiary", "LegalVerifier"];

        foreach (var roleName in defaultRoles)
        {
            if (!await db.Roles.AnyAsync(r => r.RoleName == roleName))
            {
                db.Roles.Add(new Role { RoleName = roleName });
            }
        }

        await db.SaveChangesAsync();

        // 2. Khởi tạo Gói Miễn Phí mặc định nếu chưa có
        if (!await db.SubscriptionPlans.AnyAsync(p => p.Price == 0m))
        {
            db.SubscriptionPlans.Add(new SubscriptionPlan
            {
                PlanName = "Gói Miễn Phí",
                MaxVaults = 1,
                MaxStorageBytes = 1_073_741_824, // 1 GB
                Price = 0m,
                DurationDays = 36500, // Vô thời hạn
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        // 3. Tạo tài khoản Admin hệ thống mặc định nếu chưa tồn tại
        if (!adminExists)
        {
            var adminRole = await db.Roles.SingleAsync(r => r.RoleName == "Admin");
            var now = DateTime.UtcNow;

            var adminUser = new User
            {
                FullName = "System Administrator",
                Email = adminEmail,
                Status = "Active",
                CreatedAt = now,
                UpdatedAt = now
            };

            adminUser.Roles.Add(adminRole);

            adminUser.Authentications.Add(new Authentication
            {
                PasswordHash = HashPassword(adminBootstrapPassword!),
                CreatedAt = now,
                UpdatedAt = now
            });

            db.Users.Add(adminUser);
            await db.SaveChangesAsync();
        }
    }

    private static string HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, 600000, HashAlgorithmName.SHA256, 32);
        return $"PBKDF2-SHA256$600000${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }
}