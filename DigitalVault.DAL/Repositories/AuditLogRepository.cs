using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public class AuditLogRepository : IAuditLogRepository
{
    private readonly DigitalVaultDbContext _context;

    public AuditLogRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public async Task AddAsync(AuditLog log, CancellationToken cancellationToken = default)
    {
        await _context.AuditLogs.AddAsync(log, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }
}
