using System.Data;
using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Repositories;

public sealed class VaultRepository(DigitalVaultDbContext db) : IVaultRepository
{
    public Task<RefreshToken?> GetRefreshTokenAsync(string token, CancellationToken ct)
        => db.RefreshTokens.SingleOrDefaultAsync(x => x.Token == token, ct);

    public Task<User?> User(int id, CancellationToken ct)
        => db.Users.Include(x => x.Roles).Include(x => x.Authentications).Include(x => x.TwoFactorAuths).SingleOrDefaultAsync(x => x.UserId == id, ct);

    public Task<User?> LoginUser(string email, CancellationToken ct)
        => db.Users.Include(x => x.Roles).Include(x => x.Authentications).Include(x => x.TwoFactorAuths).SingleOrDefaultAsync(x => x.Email.ToUpper() == email.ToUpper(), ct);

    public Task<User?> UserByEmail(string email, CancellationToken ct)
        => db.Users.Include(x => x.Roles).SingleOrDefaultAsync(x => x.Email.ToUpper() == email.ToUpper(), ct);

    public Task<User?> UserByPhone(string phone, CancellationToken ct)
        => db.Users.FirstOrDefaultAsync(x => x.Phone == phone, ct);

    public Task<User?> UserByIdentityNumber(string identityNumber, CancellationToken ct)
        => db.Users.FirstOrDefaultAsync(x => x.IdentityNumber == identityNumber, ct);

    public Task<Role?> Role(string name, CancellationToken ct)
        => db.Roles.SingleOrDefaultAsync(x => x.RoleName == name, ct);

    public async Task Register(User user, string defaultRole, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var role = db.Database.IsSqlServer()
                    ? await db.Roles.FromSqlInterpolated($"SELECT [RoleId], [RoleName] FROM [ROLES] WITH (UPDLOCK, HOLDLOCK) WHERE [RoleName] = {defaultRole}").SingleOrDefaultAsync(ct)
                    : await Role(defaultRole, ct);
                role ??= new Role { RoleName = defaultRole };
                user.Roles.Clear();
                user.Roles.Add(role);

                var freePlan = await db.SubscriptionPlans.FirstOrDefaultAsync(x => x.IsActive && x.Price == 0, ct);
                if (freePlan != null && !user.UserSubscriptions.Any())
                {
                    var now = DateTime.UtcNow;
                    user.UserSubscriptions.Add(new UserSubscription
                    {
                        PlanId = freePlan.PlanId,
                        StartDate = now,
                        EndDate = DateTime.UtcNow.AddYears(100),
                        Status = "Active"
                    });
                }

                db.Users.Add(user);
                await Save(ct);
                await transaction.CommitAsync(ct);
                return;
            }
            catch (DbUpdateException ex) when (attempt < 2 && ex.InnerException is SqlException { Number: 1205 })
            {
                ResetRegistrationForRetry(user);
                await Task.Delay(TimeSpan.FromMilliseconds(50 * (attempt + 1)), ct);
            }
            catch (SqlException ex) when (attempt < 2 && ex.Number == 1205)
            {
                ResetRegistrationForRetry(user);
                await Task.Delay(TimeSpan.FromMilliseconds(50 * (attempt + 1)), ct);
            }
        }
    }

    private void ResetRegistrationForRetry(User user)
    {
        db.ChangeTracker.Clear();
        user.UserId = 0;
        foreach (var auth in user.Authentications) { auth.AuthId = 0; auth.UserId = 0; }
        user.Roles.Clear();
        user.UserSubscriptions.Clear();
    }

    public void Add<T>(T entity) where T : class => db.Add(entity);

    public async Task Save(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new RepositoryConflictException(); }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 }) { throw new RepositoryDuplicateException(); }
    }

    public async Task<IReadOnlyList<Vault>> GetByOwnerIdAsync(int ownerId, string? status, CancellationToken cancellationToken = default)
    {
        var query = db.DigitalVaults
            .Include(v => v.DigitalAssets)
            .Include(v => v.ExecutorAssignments)
                .ThenInclude(ea => ea.Executor)
            .Where(v => v.OwnerId == ownerId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(v => v.Status == status);
        }

        return await query
            .OrderByDescending(v => v.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public Task<Vault?> GetByIdAsync(int vaultId, CancellationToken cancellationToken = default)
        => db.DigitalVaults.FirstOrDefaultAsync(v => v.VaultId == vaultId, cancellationToken);

    public Task<Vault?> GetByIdWithDetailsAsync(int vaultId, CancellationToken cancellationToken = default)
        => db.DigitalVaults
            .Include(v => v.DigitalAssets)
            .Include(v => v.ExecutorAssignments)
                .ThenInclude(ea => ea.Executor)
            .Include(v => v.HandoverRequests)
            .FirstOrDefaultAsync(v => v.VaultId == vaultId, cancellationToken);

    public Task<int> CountNonClosedByOwnerAsync(int ownerId, CancellationToken cancellationToken = default)
        => db.DigitalVaults.CountAsync(v => v.OwnerId == ownerId && v.Status != "Closed", cancellationToken);

    public Task<bool> HasInProgressHandoverAsync(int vaultId, CancellationToken cancellationToken = default)
        => db.HandoverRequests.AnyAsync(
            hr => hr.VaultId == vaultId && (hr.Status == "Submitted" || hr.Status == "In_Progress"),
            cancellationToken);

    public Task<bool> HasHandoverLockAsync(int vaultId, CancellationToken cancellationToken = default)
        => db.HandoverRequests.AnyAsync(
            hr => hr.VaultId == vaultId
                  && (hr.Status == "Submitted"
                      || hr.Status == "In_Progress"
                      || hr.Status == "Need_More_Info"
                      || hr.Status == "Approved"
                      || hr.Status == "Completed"),
            cancellationToken);

    public async Task AddAsync(Vault vault, CancellationToken cancellationToken = default)
    {
        await db.DigitalVaults.AddAsync(vault, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(Vault vault, CancellationToken cancellationToken = default)
    {
        db.DigitalVaults.Update(vault);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task CloseVaultAsync(Vault vault, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var draftRequests = await db.HandoverRequests
            .Include(hr => hr.HandoverCases)
            .Where(hr => hr.VaultId == vault.VaultId && hr.Status == "Draft")
            .ToListAsync(cancellationToken);

        foreach (var req in draftRequests)
        {
            req.Status = "Cancelled";
            foreach (var hc in req.HandoverCases)
            {
                if (hc.Status != "Completed" && hc.Status != "Cancelled")
                {
                    hc.Status = "Cancelled";
                }
            }
        }

        db.DigitalVaults.Update(vault);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

public sealed class RepositoryConflictException : Exception;
public sealed class RepositoryDuplicateException : Exception;
