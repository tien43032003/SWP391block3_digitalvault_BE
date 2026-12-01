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
}
