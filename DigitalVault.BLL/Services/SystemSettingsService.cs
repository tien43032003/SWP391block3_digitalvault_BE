using System.Globalization;
using DigitalVault.BLL.DTOs;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalVault.BLL.Services;

public static class SystemSettingKeys
{
    public const string ProofOfLifeFrequencyDays = "proofOfLife.frequencyDays";
    public const string ProofOfLifeGracePeriodDays = "proofOfLife.gracePeriodDays";
    public const string UploadMaxFileSizeMb = "upload.maxFileSizeMb";
    public const string OtpExpiryMinutes = "otp.expiryMinutes";
    public const string DisputeReviewDays = "dispute.reviewDays";
}

public interface ISystemSettingsService
{
    Task<int> GetIntAsync(string key, int fallback, CancellationToken ct);
    Task<IReadOnlyList<SystemSettingDto>> GetAllAsync(CancellationToken ct);
    Task<IReadOnlyList<SystemSettingDto>> UpdateAsync(int adminUserId, UpdateSystemSettingsInput input, CancellationToken ct);
}

public sealed class SystemSettingsService(IVaultRepository repository) : ISystemSettingsService
{
    private static readonly IReadOnlyDictionary<string, (int Min, int Max, string Label)> Rules =
        new Dictionary<string, (int Min, int Max, string Label)>(StringComparer.Ordinal)
        {
            [SystemSettingKeys.ProofOfLifeFrequencyDays] = (1, 365, "Số ngày giữa hai lần tưới cây"),
            [SystemSettingKeys.ProofOfLifeGracePeriodDays] = (1, 90, "Số ngày ân hạn sau khi quá hạn"),
            [SystemSettingKeys.UploadMaxFileSizeMb] = (1, 10, "Dung lượng tối đa mỗi tệp (MB)"),
            [SystemSettingKeys.OtpExpiryMinutes] = (1, 60, "Thời hạn mã OTP (phút)"),
            [SystemSettingKeys.DisputeReviewDays] = (1, 90, "Số ngày xử lý khiếu nại")
        };

    public async Task<int> GetIntAsync(string key, int fallback, CancellationToken ct)
    {
        var setting = await repository.GetSystemSetting(key, ct);
        if (setting is not null &&
            int.TryParse(setting.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed > 0)
        {
            return parsed;
        }
        return fallback;
    }

    public async Task<IReadOnlyList<SystemSettingDto>> GetAllAsync(CancellationToken ct)
    {
        var items = await repository.GetSystemSettings(ct);
        return items
            .Select(s => new SystemSettingDto(
                s.SettingKey,
                s.Value,
                s.Description,
                DateTime.SpecifyKind(s.UpdatedAt, DateTimeKind.Utc)))
            .ToList();
    }

    public static string ValidateSettingValue(string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            !int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ||
            parsed <= 0)
        {
            throw new WorkflowException(400, $"Giá trị của '{key}' phải là số nguyên dương.");
        }

        if (Rules.TryGetValue(key, out var rule) && (parsed < rule.Min || parsed > rule.Max))
        {
            throw new WorkflowException(400, $"{rule.Label} ('{key}') phải nằm trong khoảng từ {rule.Min} đến {rule.Max}.");
        }

        return parsed.ToString(CultureInfo.InvariantCulture);
    }

    public async Task<IReadOnlyList<SystemSettingDto>> UpdateAsync(int adminUserId, UpdateSystemSettingsInput input, CancellationToken ct)
    {
        if (input.Items is null || input.Items.Count == 0)
            throw new WorkflowException(400, "Danh sách thông số cần cập nhật không được để trống.");

        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var existingRows = await repository.GetSystemSettings(ct);
        var byKey = existingRows.ToDictionary(s => s.SettingKey, StringComparer.Ordinal);
        var now = DateTime.UtcNow;
        var changed = false;

        foreach (var item in input.Items)
        {
            var key = item.Key?.Trim() ?? "";
            if (string.IsNullOrEmpty(key))
                throw new WorkflowException(400, "Khóa cấu hình không được để trống.");

            if (!seenKeys.Add(key))
                throw new WorkflowException(400, $"Khóa cấu hình '{key}' bị trùng lặp trong yêu cầu.");

            if (!byKey.TryGetValue(key, out var existing))
                throw new WorkflowException(400, $"Khóa cấu hình '{key}' không tồn tại.");

            var normalizedValue = ValidateSettingValue(existing.SettingKey, item.Value);
            if (!string.Equals(existing.Value, normalizedValue, StringComparison.Ordinal))
            {
                existing.Value = normalizedValue;
                existing.UpdatedAt = now;
                existing.UpdatedBy = adminUserId;
                changed = true;
            }
        }

        if (changed)
        {
            repository.Add(new AuditLog
            {
                UserId = adminUserId,
                Action = "UpdateSystemSettings",
                EntityType = "SystemSetting",
                EntityId = null,
                Result = "Success",
                Timestamp = now
            });
            await repository.Save(ct);
        }

        return existingRows
            .Select(s => new SystemSettingDto(
                s.SettingKey,
                s.Value,
                s.Description,
                DateTime.SpecifyKind(s.UpdatedAt, DateTimeKind.Utc)))
            .ToList();
    }
}

public static class SystemSettingsScopeReader
{
    public static async Task<int> GetIntAsync(IServiceScopeFactory? scopeFactory, string key, int fallback, CancellationToken ct)
    {
        if (scopeFactory is null) return fallback;
        await using var scope = scopeFactory.CreateAsyncScope();
        var settings = scope.ServiceProvider.GetService<ISystemSettingsService>();
        return settings is null ? fallback : await settings.GetIntAsync(key, fallback, ct);
    }
}
