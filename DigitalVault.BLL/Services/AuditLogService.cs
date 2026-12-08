using DigitalVault.BLL.Common;
using DigitalVault.BLL.DTOs.AuditLogs;
using DigitalVault.BLL.DTOs.Common;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;
using Microsoft.Extensions.Logging;

namespace DigitalVault.BLL.Services;

public class AuditLogService : IAuditLogService
{
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly ICurrentUserService _currentUserService;
    private readonly ILogger<AuditLogService> _logger;

    public AuditLogService(
        IAuditLogRepository auditLogRepository,
        ICurrentUserService currentUserService,
        ILogger<AuditLogService> logger)
    {
        _auditLogRepository = auditLogRepository;
        _currentUserService = currentUserService;
        _logger = logger;
    }

    public async Task RecordAsync(
        int? userId,
        string action,
        string? entityType,
        int? entityId,
        string result,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var entry = new AuditLog
            {
                UserId = userId,
                Action = action,
                EntityType = entityType,
                EntityId = entityId,
                Timestamp = DateTime.UtcNow,
                Ipaddress = _currentUserService.IpAddress,
                Result = result
            };

            await _auditLogRepository.AddAsync(entry, cancellationToken);
            await _auditLogRepository.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            // Không để lỗi ghi audit phụ làm crash luồng hoặc che khuất lỗi gốc
            _logger.LogError(ex, "Failed to write audit log for action {Action}", action);
        }
    }

    public async Task<PagedResultDto<AuditLogDto>> GetAllAsync(AuditLogFilterDto filter, CancellationToken cancellationToken = default)
    {
        _currentUserService.RequireRole(RoleNames.Admin);
        return await QueryPagedAsync(filter, filter.UserId, cancellationToken);
    }

    public async Task<PagedResultDto<AuditLogDto>> GetMyLogsAsync(AuditLogFilterDto filter, CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.RequireUserId();
        return await QueryPagedAsync(filter, userId, cancellationToken);
    }

    private async Task<PagedResultDto<AuditLogDto>> QueryPagedAsync(
        AuditLogFilterDto filter,
        int? scopedUserId,
        CancellationToken cancellationToken)
    {
        var safePage = Math.Max(1, filter.Page);
        var safePageSize = Math.Clamp(filter.PageSize, 1, 100);

        var (items, totalCount) = await _auditLogRepository.QueryAsync(
            scopedUserId,
            filter.Action,
            filter.EntityType,
            filter.Result,
            filter.From,
            filter.To,
            safePage,
            safePageSize,
            cancellationToken);

        return new PagedResultDto<AuditLogDto>
        {
            Items = items.Select(a => new AuditLogDto
            {
                LogId = a.LogId,
                UserId = a.UserId,
                UserFullName = a.User?.FullName,
                Action = a.Action,
                EntityType = a.EntityType,
                EntityId = a.EntityId,
                Timestamp = a.Timestamp,
                IpAddress = a.Ipaddress,
                Result = a.Result
            }).ToList(),
            Page = safePage,
            PageSize = safePageSize,
            TotalCount = totalCount
        };
    }
}
