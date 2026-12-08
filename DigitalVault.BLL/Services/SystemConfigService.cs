using DigitalVault.BLL.Common;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Exceptions;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public class SystemConfigService : ISystemConfigService
{
    private readonly ISystemConfigRepository _configRepository;
    private readonly ICurrentUserService _currentUserService;
    private readonly IUserRepository _userRepository;
    private readonly IAuditLogService _auditLogService;

    public SystemConfigService(
        ISystemConfigRepository configRepository,
        ICurrentUserService currentUserService,
        IUserRepository userRepository,
        IAuditLogService auditLogService)
    {
        _configRepository = configRepository;
        _currentUserService = currentUserService;
        _userRepository = userRepository;
        _auditLogService = auditLogService;
    }

    public async Task<IReadOnlyList<SystemConfigDto>> GetAllAsync(string? category, CancellationToken cancellationToken = default)
    {
        await RequireAdminAsync(cancellationToken);
        var items = await _configRepository.GetAllAsync(category, cancellationToken);
        return items.Select(MapToDto).ToList();
    }

    public async Task<SystemConfigDto> GetByKeyAsync(string configKey, CancellationToken cancellationToken = default)
    {
        await RequireAdminAsync(cancellationToken);
        var cleanKey = NormalizeKey(configKey);
        var item = await _configRepository.GetByKeyAsync(cleanKey, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy cấu hình với khóa '{cleanKey}'.");
        return MapToDto(item);
    }

    public async Task<SystemConfigDto> UpsertAsync(string configKey, UpsertSystemConfigRequestDto dto, CancellationToken cancellationToken = default)
    {
        var adminId = await RequireAdminAsync(cancellationToken);
        var cleanKey = NormalizeKey(configKey);
        var valueType = string.IsNullOrWhiteSpace(dto.ValueType) ? "String" : dto.ValueType.Trim();
        var value = dto.ConfigValue.Trim();

        ValidateTypedValue(valueType, value);

        var entity = new SystemConfig
        {
            ConfigKey = cleanKey,
            ConfigValue = value,
            ValueType = valueType,
            Category = string.IsNullOrWhiteSpace(dto.Category) ? "General" : dto.Category.Trim(),
            Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim(),
            UpdatedBy = adminId,
            UpdatedAt = DateTime.UtcNow
        };

        await _configRepository.UpsertAsync(entity, cancellationToken);
        await _auditLogService.RecordAsync(adminId, "UPSERT_SYSTEM_CONFIG", "SYSTEM_CONFIGS", null, AuditResults.Success, cancellationToken);

        var saved = await _configRepository.GetByKeyAsync(cleanKey, cancellationToken) ?? entity;
        return MapToDto(saved);
    }

    private async Task<int> RequireAdminAsync(CancellationToken cancellationToken)
    {
        var userId = _currentUserService.RequireUserId();
        if (_currentUserService.IsInRole(DomainStatuses.Role.Admin))
        {
            return userId;
        }

        var user = await _userRepository.GetByIdWithRolesAsync(userId, cancellationToken);
        if (user == null || !user.Roles.Any(r => string.Equals(r.RoleName, DomainStatuses.Role.Admin, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ForbiddenException("Chỉ Admin mới được phép truy cập hoặc cập nhật cấu hình hệ thống.");
        }

        return userId;
    }

    private static string NormalizeKey(string configKey)
    {
        var clean = configKey?.Trim();
        if (string.IsNullOrWhiteSpace(clean) || clean.Length > 100)
        {
            throw new BadRequestException("ConfigKey không hợp lệ (tối đa 100 ký tự).");
        }
        return clean;
    }

    private static void ValidateTypedValue(string valueType, string value)
    {
        if (string.Equals(valueType, "Int", StringComparison.OrdinalIgnoreCase))
        {
            if (!int.TryParse(value, out var intVal) || intVal < 0)
            {
                throw new BadRequestException("Giá trị cấu hình kiểu Int phải là số nguyên không âm.");
            }
        }
        else if (string.Equals(valueType, "Long", StringComparison.OrdinalIgnoreCase))
        {
            if (!long.TryParse(value, out var longVal) || longVal < 0)
            {
                throw new BadRequestException("Giá trị cấu hình kiểu Long phải là số nguyên không âm.");
            }
        }
        else if (string.Equals(valueType, "Bool", StringComparison.OrdinalIgnoreCase))
        {
            if (!bool.TryParse(value, out _))
            {
                throw new BadRequestException("Giá trị cấu hình kiểu Bool phải là 'true' hoặc 'false'.");
            }
        }
    }

    private static SystemConfigDto MapToDto(SystemConfig entity)
        => new()
        {
            ConfigKey = entity.ConfigKey,
            ConfigValue = entity.ConfigValue,
            ValueType = entity.ValueType,
            Category = entity.Category,
            Description = entity.Description,
            UpdatedBy = entity.UpdatedBy,
            UpdatedByName = entity.UpdatedByNavigation?.FullName,
            UpdatedAt = entity.UpdatedAt
        };
}
