using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Repositories;

public class ProofOfLifeRepository : IProofOfLifeRepository
{
    private readonly DigitalVaultDbContext _context;

    public ProofOfLifeRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public Task<ProofOfLife?> GetByUserIdAsync(int userId, CancellationToken cancellationToken = default)
        => _context.ProofOfLives
            .Include(p => p.User)
            .OrderByDescending(p => p.CheckId)
            .FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);

    public Task<ProofOfLife?> GetByIdAsync(int checkId, CancellationToken cancellationToken = default)
        => _context.ProofOfLives
            .Include(p => p.User)
            .FirstOrDefaultAsync(p => p.CheckId == checkId, cancellationToken);

    public async Task<IReadOnlyList<ProofOfLife>> GetDueOrGracePeriodSchedulesAsync(DateTime utcNow, CancellationToken cancellationToken = default)
        => await _context.ProofOfLives
            .Include(p => p.User)
            .Where(p => (p.Status == "Active" || p.Status == "GracePeriod")
                        && p.NextPingDue <= utcNow
                        && p.User.Status == "Active")
            .OrderBy(p => p.NextPingDue)
            .ToListAsync(cancellationToken);

    public async Task AddAsync(ProofOfLife entity, CancellationToken cancellationToken = default)
    {
        await _context.ProofOfLives.AddAsync(entity, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(ProofOfLife entity, CancellationToken cancellationToken = default)
    {
        _context.ProofOfLives.Update(entity);
        await _context.SaveChangesAsync(cancellationToken);
    }
}
