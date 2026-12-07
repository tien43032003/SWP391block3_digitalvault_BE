using DigitalVault.DAL.Context;

namespace DigitalVault.DAL.Repositories;

public class HealthRepository : IHealthRepository
{
    private readonly DigitalVaultDbContext _context;

    public HealthRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public Task<bool> CanConnectAsync(CancellationToken cancellationToken = default)
        => _context.Database.CanConnectAsync(cancellationToken);
}
