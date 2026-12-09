using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using System.Data;
using DigitalVaultEntity = global::DigitalVault.DAL.Entities.DigitalVault;

namespace DigitalVault.DAL.Repositories;

public interface IVaultRepository
{
    IQueryable<User> QueryUsers();
    IQueryable<AuditLog> QueryAuditLogs();
    IQueryable<Role> QueryRoles();
    IQueryable<EncryptionKey> QueryEncryptionKeys();
    Task<List<EncryptionKey>> ActiveEncryptionKeys(CancellationToken ct);
    Task EnsureAssetEncryptionKeys(CancellationToken ct);
    Task<RefreshToken?> GetRefreshTokenAsync(string token, CancellationToken ct);
    Task<User?> User(int id, CancellationToken ct);
    Task<User?> LoginUser(string email, CancellationToken ct);
    Task<User?> UserByEmail(string email, CancellationToken ct);
    Task<User?> UserByPhone(string phone, CancellationToken ct);
    Task<User?> UserByIdentityNumber(string identityNumber, CancellationToken ct);
    Task<List<User>> UsersByRole(string role, CancellationToken ct);
    Task<Role?> Role(string name, CancellationToken ct);
    Task Register(User user, string defaultRole, CancellationToken ct);
    Task<List<DigitalVaultEntity>> OwnerVaults(int owner, CancellationToken ct);
    Task<DigitalVaultEntity?> Vault(int id, CancellationToken ct);
    Task<List<DigitalAsset>> OwnerAssets(int owner, CancellationToken ct, int? vaultId = null);
    Task<DigitalAsset?> Asset(int id, CancellationToken ct);
    Task<List<HandoverRequest>> Requests(int executor, CancellationToken ct);
    Task<HandoverRequest?> Request(int id, CancellationToken ct);
    Task<List<HandoverCase>> Inherited(int beneficiary, CancellationToken ct);
    Task<List<AssetType>> ActiveAssetTypes(CancellationToken ct);
    Task<List<AssetType>> AllAssetTypes(CancellationToken ct);
    Task<AssetType?> AssetTypeById(int id, CancellationToken ct);
    Task<AssetType?> AssetTypeByCode(string code, CancellationToken ct);
    Task<bool> IsActiveAssetTypeCode(string code, CancellationToken ct);
    void AddAssetType(AssetType assetType);
    Task<List<SystemSetting>> GetSystemSettings(CancellationToken ct);
    Task<SystemSetting?> GetSystemSetting(string key, CancellationToken ct);
    void Add<T>(T entity) where T : class;
    Task Save(CancellationToken ct);
}

public sealed class VaultRepository(DigitalVaultDbContext db) : IVaultRepository
{
    public IQueryable<User> QueryUsers() => db.Users.Include(x => x.Roles).AsNoTracking();
    // Thêm phương thức này bên dưới QueryUsers()
    public IQueryable<AuditLog> QueryAuditLogs() => db.AuditLogs.Include(a => a.User).AsNoTracking();
    public IQueryable<Role> QueryRoles() => db.Roles.Include(r => r.Users).AsNoTracking();
    public IQueryable<EncryptionKey> QueryEncryptionKeys() => db.EncryptionKeys.Include(k => k.Asset).AsNoTracking();
    public Task<List<EncryptionKey>> ActiveEncryptionKeys(CancellationToken ct)
        => db.EncryptionKeys.Include(k => k.Asset).Where(k => k.Status == "Active").ToListAsync(ct);

    public async Task EnsureAssetEncryptionKeys(CancellationToken ct)
    {
        var missingAssets = await db.DigitalAssets.AsNoTracking()
            .Where(a => !db.EncryptionKeys.Any(k => k.AssetId == a.AssetId))
            .Select(a => new { a.AssetId, a.Status, a.CreatedAt })
            .ToListAsync(ct);

        var changed = false;
        foreach (var asset in missingAssets)
        {
            db.EncryptionKeys.Add(new EncryptionKey
            {
                AssetId = asset.AssetId,
                EncryptedKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
                Algorithm = "AES-256-GCM",
                KeyVersion = 1,
                Status = asset.Status == "Active" ? "Active" : "Revoked",
                CreatedAt = asset.CreatedAt
            });
            changed = true;
        }

        var revokedAssetKeys = await db.EncryptionKeys
            .Include(k => k.Asset)
            .Where(k => k.Status == "Active" && k.Asset.Status != "Active")
            .ToListAsync(ct);

        foreach (var key in revokedAssetKeys)
        {
            key.Status = "Revoked";
            changed = true;
        }

        if (changed)
        {
            await db.SaveChangesAsync(ct);
        }
    }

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

    public Task<List<User>> UsersByRole(string role, CancellationToken ct) =>
        db.Users
          .Include(x => x.Roles)
          .Include(x => x.Authentications)
          .Where(x => x.Status == "Active" && !x.Authentications.Any(a => a.LockedUntil > DateTime.UtcNow) && x.Roles.Any(r => r.RoleName == role))
          .ToListAsync(ct);

    public Task<Role?> Role(string name, CancellationToken ct)
        => db.Roles.SingleOrDefaultAsync(x => x.RoleName == name, ct);

    public Task<List<DigitalVaultEntity>> OwnerVaults(int owner, CancellationToken ct)
        => db.DigitalVaults.AsNoTracking().Where(x => x.OwnerId == owner).OrderBy(x => x.VaultId).ToListAsync(ct);

    public Task<DigitalVaultEntity?> Vault(int id, CancellationToken ct)
        => db.DigitalVaults.Include(x => x.HandoverRequests).Include(x => x.ExecutorAssignments).SingleOrDefaultAsync(x => x.VaultId == id, ct);

    public async Task Register(User user, string defaultRole, CancellationToken ct)
    {
        // The scaffold maps User.Roles to USER_ROLES and User.Authentications to AUTHENTICATIONS.
        // Lock the role row on PostgreSQL (FOR UPDATE) so simultaneous registrations cannot create duplicate roles.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var role = db.Database.IsNpgsql()
                    ? await db.Roles.FromSqlInterpolated($"""SELECT "RoleId", "RoleName" FROM "ROLES" WHERE "RoleName" = {defaultRole} FOR UPDATE""").SingleOrDefaultAsync(ct)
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
            // Deadlock hoặc xung đột serializable của PostgreSQL (kể cả khi lỗi xảy ra lúc commit) thì thử lại
            catch (Exception ex) when (attempt < 2 && DbErrors.IsRetryableConflict(ex))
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

    private IQueryable<DigitalAsset> Assets => db.DigitalAssets.Include(x => x.Vault).ThenInclude(x => x.HandoverRequests).Include(x => x.AssetDocuments).Include(x => x.BeneficiaryAssignments).ThenInclude(x => x.Beneficiary).AsSplitQuery();

    public Task<List<DigitalAsset>> OwnerAssets(int owner, CancellationToken ct, int? vaultId = null)
        => Assets.Where(x => x.Vault.OwnerId == owner && (vaultId == null || x.VaultId == vaultId)).OrderBy(x => x.AssetId).ToListAsync(ct);

    public Task<DigitalAsset?> Asset(int id, CancellationToken ct)
        => Assets.SingleOrDefaultAsync(x => x.AssetId == id, ct);

    private IQueryable<HandoverRequest> Handovers => db.HandoverRequests.Include(x => x.Vault).ThenInclude(x => x.Owner).Include(x => x.Vault).ThenInclude(x => x.ExecutorAssignments).Include(x => x.Executor).Include(x => x.HandoverDocuments).Include(x => x.LegalVerifications).ThenInclude(x => x.Verifier).Include(x => x.HandoverCases).ThenInclude(x => x.Assignment).ThenInclude(x => x.Asset).Include(x => x.HandoverCases).ThenInclude(x => x.Assignment).ThenInclude(x => x.Beneficiary).AsSplitQuery();

    public Task<List<HandoverRequest>> Requests(int executor, CancellationToken ct)
        => Handovers.Where(x => x.ExecutorId == executor).OrderByDescending(x => x.InitiatedAt).ToListAsync(ct);

    public Task<HandoverRequest?> Request(int id, CancellationToken ct)
        => Handovers.SingleOrDefaultAsync(x => x.RequestId == id, ct);

    public Task<List<HandoverCase>> Inherited(int beneficiary, CancellationToken ct)
        => db.HandoverCases.Include(x => x.Request).ThenInclude(x => x.LegalVerifications).Include(x => x.Assignment).ThenInclude(x => x.Asset).ThenInclude(x => x.AssetDocuments).Where(x => x.Assignment.BeneficiaryId == beneficiary && x.Assignment.Status == "Active" && x.Request.LegalVerifications.Any(v => v.Status == "Approved") && (x.Status == "In_Progress" || x.Status == "Completed" || x.Status == "Received")).OrderBy(x => x.HandoverId).AsSplitQuery().ToListAsync(ct);

    public void Add<T>(T entity) where T : class => db.Add(entity);

    public Task<List<AssetType>> ActiveAssetTypes(CancellationToken ct)
        => db.AssetTypes.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.SortOrder).ThenBy(x => x.TypeId).ToListAsync(ct);

    public Task<List<AssetType>> AllAssetTypes(CancellationToken ct)
        => db.AssetTypes.AsNoTracking().OrderBy(x => x.SortOrder).ThenBy(x => x.TypeId).ToListAsync(ct);

    public Task<AssetType?> AssetTypeById(int id, CancellationToken ct)
        => db.AssetTypes.SingleOrDefaultAsync(x => x.TypeId == id, ct);

    public Task<AssetType?> AssetTypeByCode(string code, CancellationToken ct)
        => db.AssetTypes.FirstOrDefaultAsync(x => x.Code.ToUpper() == code.ToUpper(), ct);

    public Task<bool> IsActiveAssetTypeCode(string code, CancellationToken ct)
        => db.AssetTypes.AnyAsync(x => x.IsActive && x.Code.ToUpper() == code.ToUpper(), ct);

    public void AddAssetType(AssetType assetType) => db.AssetTypes.Add(assetType);

    public Task<List<SystemSetting>> GetSystemSettings(CancellationToken ct)
        => db.SystemSettings.OrderBy(x => x.SettingKey).ToListAsync(ct);

    public Task<SystemSetting?> GetSystemSetting(string key, CancellationToken ct)
        => db.SystemSettings.SingleOrDefaultAsync(x => x.SettingKey == key, ct);

    public async Task Save(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new RepositoryConflictException(); }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex)) { throw new RepositoryDuplicateException(); }
    }
}

public sealed class RepositoryConflictException : Exception;
public sealed class RepositoryDuplicateException : Exception;
