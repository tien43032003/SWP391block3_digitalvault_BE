using System.Text.Json;
using DigitalVault.BLL.Common;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Exceptions;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public class AssetTypeService : IAssetTypeService
{
    private readonly IAssetTypeRepository _assetTypeRepository;
    private readonly ICurrentUserService _currentUserService;
    private readonly IUserRepository _userRepository;
    private readonly IAuditLogService _auditLogService;

    public AssetTypeService(
        IAssetTypeRepository assetTypeRepository,
        ICurrentUserService currentUserService,
        IUserRepository userRepository,
        IAuditLogService auditLogService)
    {
        _assetTypeRepository = assetTypeRepository;
        _currentUserService = currentUserService;
        _userRepository = userRepository;
        _auditLogService = auditLogService;
    }

    public async Task<IReadOnlyList<AssetTypeDto>> GetAllAsync(bool? isActive, CancellationToken cancellationToken = default)
    {
        _currentUserService.RequireUserId();
        var items = await _assetTypeRepository.GetAllAsync(isActive, cancellationToken);
        return items.Select(MapToDto).ToList();
    }

    public async Task<AssetTypeDto> GetByIdAsync(int assetTypeId, CancellationToken cancellationToken = default)
    {
        _currentUserService.RequireUserId();
        var item = await _assetTypeRepository.GetByIdAsync(assetTypeId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy loại tài sản với mã {assetTypeId}.");
        return MapToDto(item);
    }

    public async Task<AssetTypeDto> CreateAsync(CreateAssetTypeRequestDto dto, CancellationToken cancellationToken = default)
    {
        var adminId = await RequireAdminAsync(cancellationToken);

        var code = dto.TypeCode.Trim().ToUpperInvariant();
        if (await _assetTypeRepository.GetByCodeAsync(code, cancellationToken) != null)
        {
            throw new ConflictException($"TypeCode '{code}' đã tồn tại.");
        }

        ValidateOptionalJson(dto.MetadataSchemaJson);
        var extensions = NormalizeExtensions(dto.AllowedExtensions);
        var mimeTypes = NormalizeCsv(dto.AllowedMimeTypes, "AllowedMimeTypes");

        var now = DateTime.UtcNow;
        var entity = new AssetType
        {
            TypeCode = code,
            TypeName = dto.TypeName.Trim(),
            Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim(),
            AllowedExtensions = extensions,
            AllowedMimeTypes = mimeTypes,
            MaxFileSizeBytes = dto.MaxFileSizeBytes,
            MetadataSchemaJson = string.IsNullOrWhiteSpace(dto.MetadataSchemaJson) ? null : dto.MetadataSchemaJson.Trim(),
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };

        await _assetTypeRepository.AddAsync(entity, cancellationToken);
        await _auditLogService.RecordAsync(adminId, "CREATE_ASSET_TYPE", "ASSET_TYPES", entity.AssetTypeId, AuditResults.Success, cancellationToken);
        return MapToDto(entity);
    }

    public async Task<AssetTypeDto> UpdateAsync(int assetTypeId, UpdateAssetTypeRequestDto dto, CancellationToken cancellationToken = default)
    {
        var adminId = await RequireAdminAsync(cancellationToken);
        var entity = await _assetTypeRepository.GetByIdAsync(assetTypeId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy loại tài sản với mã {assetTypeId}.");

        ValidateOptionalJson(dto.MetadataSchemaJson);
        entity.TypeName = dto.TypeName.Trim();
        entity.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
        entity.AllowedExtensions = NormalizeExtensions(dto.AllowedExtensions);
        entity.AllowedMimeTypes = NormalizeCsv(dto.AllowedMimeTypes, "AllowedMimeTypes");
        entity.MaxFileSizeBytes = dto.MaxFileSizeBytes;
        entity.MetadataSchemaJson = string.IsNullOrWhiteSpace(dto.MetadataSchemaJson) ? null : dto.MetadataSchemaJson.Trim();
        entity.UpdatedAt = DateTime.UtcNow;

        await _assetTypeRepository.UpdateAsync(entity, cancellationToken);
        await _auditLogService.RecordAsync(adminId, "UPDATE_ASSET_TYPE", "ASSET_TYPES", entity.AssetTypeId, AuditResults.Success, cancellationToken);
        return MapToDto(entity);
    }

    public async Task<AssetTypeDto> SetActiveAsync(int assetTypeId, bool isActive, CancellationToken cancellationToken = default)
    {
        var adminId = await RequireAdminAsync(cancellationToken);
        var entity = await _assetTypeRepository.GetByIdAsync(assetTypeId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy loại tài sản với mã {assetTypeId}.");

        entity.IsActive = isActive;
        entity.UpdatedAt = DateTime.UtcNow;

        await _assetTypeRepository.UpdateAsync(entity, cancellationToken);
        await _auditLogService.RecordAsync(adminId, isActive ? "ACTIVATE_ASSET_TYPE" : "DEACTIVATE_ASSET_TYPE", "ASSET_TYPES", entity.AssetTypeId, AuditResults.Success, cancellationToken);
        return MapToDto(entity);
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
            throw new ForbiddenException("Chỉ Admin mới được phép quản lý cấu hình loại tài sản.");
        }

        return userId;
    }

    private static string NormalizeExtensions(string raw)
    {
        var parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.StartsWith('.') ? p.ToLowerInvariant() : "." + p.ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (parts.Count == 0)
        {
            throw new BadRequestException("AllowedExtensions phải có ít nhất một định dạng hợp lệ (vd: .pdf,.png).");
        }

        var joined = string.Join(",", parts);
        if (joined.Length > 500)
        {
            throw new BadRequestException("AllowedExtensions vượt quá 500 ký tự.");
        }

        return joined;
    }

    private static string NormalizeCsv(string raw, string fieldName)
    {
        var parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (parts.Count == 0)
        {
            throw new BadRequestException($"{fieldName} phải có ít nhất một giá trị hợp lệ.");
        }

        var joined = string.Join(",", parts);
        if (joined.Length > 500)
        {
            throw new BadRequestException($"{fieldName} vượt quá 500 ký tự.");
        }

        return joined;
    }

    private static void ValidateOptionalJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        try
        {
            using var _ = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new BadRequestException("MetadataSchemaJson không phải JSON hợp lệ.");
        }
    }

    private static AssetTypeDto MapToDto(AssetType entity)
        => new()
        {
            AssetTypeId = entity.AssetTypeId,
            TypeCode = entity.TypeCode,
            TypeName = entity.TypeName,
            Description = entity.Description,
            AllowedExtensions = entity.AllowedExtensions,
            AllowedMimeTypes = entity.AllowedMimeTypes,
            MaxFileSizeBytes = entity.MaxFileSizeBytes,
            MetadataSchemaJson = entity.MetadataSchemaJson,
            IsActive = entity.IsActive,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt
        };
}
