using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface IAuditLogRepository
{
    Task AddAsync(AuditLog log, CancellationToken cancellationToken = default);
}
