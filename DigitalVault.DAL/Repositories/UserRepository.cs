using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Repositories;

public class UserRepository : IUserRepository
{
    private readonly DigitalVaultDbContext _context;

    public UserRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public Task<User?> GetByIdWithRolesAsync(int userId, CancellationToken cancellationToken = default)
        => _context.Users
            .AsNoTracking()
            .Include(u => u.Roles)
            .FirstOrDefaultAsync(u => u.UserId == userId, cancellationToken);

    public Task<List<int>> GetActiveUserIdsByRoleAsync(string roleName, CancellationToken cancellationToken = default)
        => _context.Users
            .AsNoTracking()
            .Where(u => u.Status == "Active" && u.Roles.Any(r => r.RoleName == roleName))
            .Select(u => u.UserId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<User>> GetActiveUsersByRoleAsync(string roleName, CancellationToken cancellationToken = default)
        => await _context.Users
            .Where(u => u.Status == "Active"
                        && !u.Authentications.Any(a => a.LockedUntil > DateTime.UtcNow)
                        && u.Roles.Any(r => r.RoleName == roleName))
            .OrderBy(u => u.UserId)
            .ToListAsync(cancellationToken);

    public async Task<SubscriptionPlan?> GetEffectivePlanAsync(int userId, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        var activeUserPlan = await _context.UserSubscriptions
            .Where(s => s.UserId == userId && s.Status == "Active" && s.EndDate >= now)
            .OrderByDescending(s => s.EndDate)
            .Select(s => s.Plan)
            .FirstOrDefaultAsync(cancellationToken);

        if (activeUserPlan != null)
        {
            return activeUserPlan;
        }

        return await _context.SubscriptionPlans
            .Where(p => p.IsActive && p.Price == 0)
            .OrderBy(p => p.PlanId)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
