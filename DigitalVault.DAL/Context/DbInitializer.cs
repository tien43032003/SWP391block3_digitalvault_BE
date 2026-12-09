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

        // 2.5. Khởi tạo danh mục loại tài sản mặc định
        await SeedDefaultsAsync(db);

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

    public static async Task SeedDefaultsAsync(DigitalVaultDbContext db)
    {
        var defaultAssetTypes = new (string Code, string Name, int SortOrder)[]
        {
            ("SafeCode", "Mật khẩu két sắt", 1),
            ("DigitalKey", "Khóa số", 2),
            ("SocialAccount", "Tài khoản mạng xã hội", 3),
            ("Photo", "Hình ảnh", 4),
            ("Diary", "Nhật ký", 5),
            ("Will", "Di chúc", 6),
            ("Memento", "Kỷ vật tinh thần", 7)
        };

        var existingCodes = await db.AssetTypes
            .Select(x => x.Code)
            .ToListAsync();
        var existingSet = new HashSet<string>(existingCodes, StringComparer.OrdinalIgnoreCase);
        var now = DateTime.UtcNow;
        var added = false;

        foreach (var (code, name, sortOrder) in defaultAssetTypes)
        {
            if (existingSet.Contains(code)) continue;
            db.AssetTypes.Add(new AssetType
            {
                Code = code,
                Name = name,
                IsActive = true,
                SortOrder = sortOrder,
                CreatedAt = now,
                UpdatedAt = now
            });
            added = true;
        }

        if (added)
        {
            await db.SaveChangesAsync();
        }

        var defaultSettings = new (string Key, string Value, string Description)[]
        {
            ("proofOfLife.frequencyDays", "30", "Số ngày giữa hai lần tưới cây (điểm danh)"),
            ("proofOfLife.gracePeriodDays", "7", "Số ngày ân hạn sau khi quá hạn"),
            ("upload.maxFileSizeMb", "10", "Dung lượng tối đa mỗi tệp (MB)"),
            ("otp.expiryMinutes", "5", "Thời hạn mã OTP (phút)"),
            ("dispute.reviewDays", "7", "Số ngày để người thẩm định xử lý khiếu nại")
        };

        var existingKeys = await db.SystemSettings
            .Select(x => x.SettingKey)
            .ToListAsync();
        var existingKeySet = new HashSet<string>(existingKeys, StringComparer.Ordinal);
        var settingsAdded = false;

        foreach (var (key, value, description) in defaultSettings)
        {
            if (existingKeySet.Contains(key)) continue;
            db.SystemSettings.Add(new SystemSetting
            {
                SettingKey = key,
                Value = value,
                Description = description,
                UpdatedAt = now,
                UpdatedBy = null
            });
            settingsAdded = true;
        }

        if (settingsAdded)
        {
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