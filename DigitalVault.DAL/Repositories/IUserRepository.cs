using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface IUserRepository
{
    Task<User?> GetByIdWithRolesAsync(int userId, CancellationToken cancellationToken = default);
    Task<List<int>> GetActiveUserIdsByRoleAsync(string roleName, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<User>> GetActiveUsersByRoleAsync(string roleName, CancellationToken cancellationToken = default);
    Task<SubscriptionPlan?> GetEffectivePlanAsync(int userId, CancellationToken cancellationToken = default);
}
