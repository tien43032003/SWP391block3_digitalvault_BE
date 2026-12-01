using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface IVaultRepository
{
    Task<RefreshToken?> GetRefreshTokenAsync(string token, CancellationToken ct);
    Task<User?> User(int id, CancellationToken ct);
    Task<User?> LoginUser(string email, CancellationToken ct);
    Task<User?> UserByEmail(string email, CancellationToken ct);
    Task<User?> UserByPhone(string phone, CancellationToken ct);
    Task<User?> UserByIdentityNumber(string identityNumber, CancellationToken ct);
    Task<Role?> Role(string name, CancellationToken ct);
    Task Register(User user, string defaultRole, CancellationToken ct);
    void Add<T>(T entity) where T : class;
    Task Save(CancellationToken ct);
}
