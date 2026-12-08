using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface IAuditLogRepository
{
    Task AddAsync(AuditLog log, CancellationToken cancellationToken = default);
    Task<(List<AuditLog> Items, int TotalCount)> QueryAsync(
        int? userId,
        string? action,
        string? entityType,
        string? result,
        DateTime? from,
        DateTime? to,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
