using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Repositories;

public interface ISigningKeyRepository
{
    Task<UserSigningKey?> GetActiveByUserIdAsync(int userId, CancellationToken ct = default);
    Task<UserSigningKey> RegisterKeyAsync(int userId, string publicKeyPem, DateTime now, CancellationToken ct = default);
}

public sealed class SigningKeyRepository(DigitalVaultDbContext db) : ISigningKeyRepository
{
    public Task<UserSigningKey?> GetActiveByUserIdAsync(int userId, CancellationToken ct = default)
        => db.UserSigningKeys
            .AsNoTracking()
            .SingleOrDefaultAsync(k => k.UserId == userId && k.Status == "Active", ct);

    public async Task<UserSigningKey> RegisterKeyAsync(int userId, string publicKeyPem, DateTime now, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var activeKeys = await db.UserSigningKeys
            .Where(k => k.UserId == userId && k.Status == "Active")
            .ToListAsync(ct);

        if (activeKeys.Count > 0)
        {
            foreach (var oldKey in activeKeys)
            {
                oldKey.Status = "Revoked";
                oldKey.RevokedAt = now;
            }

            // Lưu trước khi chèn khóa mới để không vi phạm unique filtered index UX_USER_SIGNING_KEYS_Active
            await db.SaveChangesAsync(ct);
        }

        var newKey = new UserSigningKey
        {
            UserId = userId,
            PublicKeyPem = publicKeyPem,
            Status = "Active",
            CreatedAt = now
        };

        db.UserSigningKeys.Add(newKey);
        await db.SaveChangesAsync(ct);

        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Action = "RegisterSigningKey",
            EntityType = "UserSigningKey",
            EntityId = newKey.KeyId,
            Result = "Success",
            Timestamp = now
        });

        db.Notifications.Add(new Notification
        {
            UserId = userId,
            Type = "Security",
            Title = "Đã cập nhật khóa ký số",
            Message = "Khóa ký số công khai mới của bạn đã được đăng ký thành công. Các khóa cũ (nếu có) đã được thu hồi.",
            IsRead = false,
            CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return newKey;
    }
}
