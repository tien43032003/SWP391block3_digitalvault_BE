using DigitalVault.BLL.DTOs.AuditLogs;
using DigitalVault.BLL.DTOs.Common;

namespace DigitalVault.BLL.Services;

public interface IAuditLogService
{
    Task RecordAsync(int? userId, string action, string? entityType, int? entityId, string result, CancellationToken cancellationToken = default);
    Task<PagedResultDto<AuditLogDto>> GetAllAsync(AuditLogFilterDto filter, CancellationToken cancellationToken = default);
    Task<PagedResultDto<AuditLogDto>> GetMyLogsAsync(AuditLogFilterDto filter, CancellationToken cancellationToken = default);
}
