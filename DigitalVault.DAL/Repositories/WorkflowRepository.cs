using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;
using DigitalVaultEntity = global::DigitalVault.DAL.Entities.DigitalVault;

namespace DigitalVault.DAL.Repositories;

public sealed record HandoverOverviewRow(int RequestId, int VaultId, string VaultName, int OwnerId, string OwnerName,
    int ExecutorId, string ExecutorName, string RequestType, string Status, DateTime InitiatedAt,
    DateTime? SubmittedAt, DateTime? CompletedAt, bool IsAssignedToMe);
public sealed record AdminHandoverRow(int RequestId, int VaultId, string VaultName, int OwnerId, string OwnerName,
    int ExecutorId, string ExecutorName, string RequestType, string Status, DateTime InitiatedAt,
    DateTime? SubmittedAt, DateTime? CompletedAt);
public sealed record ExecutorOptionRow(int UserId, string FullName);
public sealed record OwnerDeclineRow(int RequestId, string? Message, DateTime? DeclinedAt);

public interface IWorkflowRepository
{
    Task<List<OwnerDeclineRow>> OwnerDeclines(int ownerId, int[] requestIds, CancellationToken ct);
    Task<List<ExecutorOptionRow>> ExecutorOptions(int ownerId, int? vaultId, string? search, int page, int size, DateTime now, CancellationToken ct);
    Task<DateTime?> LastLifeConfirmation(int ownerId, CancellationToken ct);
    Task<int> CountLifeCheckInDays(int ownerId, CancellationToken ct);
    Task<(int FrequencyDays, int GracePeriodDays)> GetProofOfLifeScheduleAsync(CancellationToken ct);
    Task<DateTime> ConfirmLife(int ownerId, DateTime now, CancellationToken ct);
    Task<DateTime> ConfirmLife(int ownerId, DateTime now, int frequencyDays, int gracePeriodDays, CancellationToken ct);
    Task<List<ProofOfLife>> ActiveProofOfLives(CancellationToken ct);
    Task<bool> HasOwnerDeathRecord(int ownerId, CancellationToken ct);
    Task<List<HandoverRequest>> OwnerDeathReports(int ownerId, CancellationToken ct);
    Task<List<HandoverOverviewRow>> Overview(int executor, int page, int size, string? status, int? ownerId, bool assignedOnly, CancellationToken ct);
    Task<(int TotalCount, List<AdminHandoverRow> Items)> AdminHandovers(int page, int size, string? status, int? ownerId, CancellationToken ct);
    Task<List<HandoverRequest>> ApprovedOwnerRequests(int ownerId, CancellationToken ct);
    Task<DigitalVaultEntity?> VaultGraph(int id, CancellationToken ct);
    Task<DigitalAsset?> AssetGraph(int id, CancellationToken ct);
    Task<HandoverRequest?> RequestGraph(int id, CancellationToken ct);
    Task<List<HandoverRequest>> UserRequests(int user, string kind, int page, int size, string? status, CancellationToken ct);
    Task<List<HandoverCase>> BeneficiaryCases(int user, int page, int size, CancellationToken ct);
    Task<HandoverCase?> Case(int id, CancellationToken ct);
    Task<List<AuditLog>> HandoverHistoryAuditLogs(int requestId, int vaultId, int[] assetDocumentIds, CancellationToken ct);
    Task<bool> HasOpenDisputeForAsset(int assetId, CancellationToken ct);
    Task<bool> HasOpenDisputeByUserOnAsset(int assetId, int userId, CancellationToken ct);
    Task<List<Dispute>> AssetDisputes(int assetId, CancellationToken ct);
    Task<List<Dispute>> LegalDisputes(int verifierUserId, string? status, CancellationToken ct);
    Task<Dispute?> DisputeGraph(int disputeId, CancellationToken ct);
    void AddDispute(Dispute dispute);
    Task<List<Notification>> Notifications(int user, int page, int size, CancellationToken ct);
    Task<Notification?> Notification(int user, int id, CancellationToken ct);
    Task<List<ExecutorAssignment>> ExecutorAssignments(int user, CancellationToken ct);
}
public sealed class WorkflowRepository(DigitalVaultDbContext db) : IWorkflowRepository
{
    public Task<List<OwnerDeclineRow>> OwnerDeclines(int ownerId, int[] requestIds, CancellationToken ct) =>
        db.HandoverRequests.AsNoTracking().Where(r => requestIds.Contains(r.RequestId) && r.Vault.OwnerId == ownerId && r.Status == "Declined")
            .Select(r => new OwnerDeclineRow(r.RequestId,
                db.Notifications.Where(n => n.UserId == ownerId && n.Title == "Executor declined handover" && n.Message.StartsWith("Handover #" + r.RequestId + ": "))
                    .OrderByDescending(n => n.NotificationId).Select(n => n.Message).FirstOrDefault(),
                db.AuditLogs.Where(a => a.Action == "DeclineHandover" && a.EntityType == "HandoverRequest" && a.EntityId == r.RequestId && a.UserId == r.ExecutorId)
                    .OrderByDescending(a => a.Timestamp).Select(a => (DateTime?)a.Timestamp).FirstOrDefault()))
            .ToListAsync(ct);

    public Task<List<ExecutorOptionRow>> ExecutorOptions(int ownerId, int? vaultId, string? search, int page, int size, DateTime now, CancellationToken ct)
    {
        var query = db.Users.AsNoTracking().Where(u => u.UserId != ownerId && u.Status == "Active" &&
            u.Roles.Any(r => r.RoleName == "Executor") && !u.Authentications.Any(a => a.LockedUntil > now) &&
            !db.HandoverRequests.Any(hr =>
                hr.Vault.OwnerId == u.UserId &&
                hr.Status != "Cancelled" && hr.Status != "Rejected" && hr.Status != "Declined" &&
                db.AuditLogs.Any(a =>
                    (a.Action == "UploadDeathCertificate" && a.EntityType == "HandoverRequest" && a.EntityId == hr.RequestId) ||
                    ((a.Action == "ReportOwnerDeceased" || a.Action == "ConfirmOwnerDeceased") && a.EntityType == "User" && a.EntityId == u.UserId))));
        if (vaultId is not null)
            query = query.Where(u => !db.BeneficiaryAssignments.Any(b => b.Asset.VaultId == vaultId && b.BeneficiaryId == u.UserId && b.Status == "Active"));
        if (search is not null)
        {
            var term = search.ToUpperInvariant();
            query = query.Where(u => u.FullName.ToUpper().Contains(term));
        }
        return query.OrderBy(u => u.FullName).ThenBy(u => u.UserId).Skip((page - 1) * size).Take(size)
            .Select(u => new ExecutorOptionRow(u.UserId, u.FullName)).ToListAsync(ct);
    }

    public Task<DateTime?> LastLifeConfirmation(int ownerId, CancellationToken ct) => db.ProofOfLives.AsNoTracking()
        .Where(p => p.UserId == ownerId).OrderByDescending(p => p.LastPingAt)
        .Select(p => (DateTime?)p.LastPingAt).FirstOrDefaultAsync(ct);

    public async Task<int> CountLifeCheckInDays(int ownerId, CancellationToken ct)
    {
        var timestamps = await db.AuditLogs.AsNoTracking()
            .Where(a => a.UserId == ownerId && a.Action == "ConfirmAlive" && a.Result == "Success")
            .Select(a => a.Timestamp)
            .ToListAsync(ct);

        return timestamps
            .Select(t => (t.Kind == DateTimeKind.Local ? t.ToUniversalTime() : DateTime.SpecifyKind(t, DateTimeKind.Utc)).Date)
            .Distinct()
            .Count();
    }

    public async Task<(int FrequencyDays, int GracePeriodDays)> GetProofOfLifeScheduleAsync(CancellationToken ct)
    {
        const int defaultFrequencyDays = 30;
        const int defaultGracePeriodDays = 7;

        var connection = db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(ct);
        }

        try
        {
            var currentTx = db.Database.CurrentTransaction?.GetDbTransaction();

            await using (var checkCmd = connection.CreateCommand())
            {
                checkCmd.Transaction = currentTx;
                checkCmd.CommandText = db.Database.IsNpgsql()
                    ? """SELECT 1 FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'SYSTEM_SETTINGS' LIMIT 1"""
                    : """SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'SYSTEM_SETTINGS' LIMIT 1""";
                var exists = await checkCmd.ExecuteScalarAsync(ct);
                if (exists is null or DBNull)
                {
                    return (defaultFrequencyDays, defaultGracePeriodDays);
                }
            }

            var frequencyDays = defaultFrequencyDays;
            var gracePeriodDays = defaultGracePeriodDays;

            await using var queryCmd = connection.CreateCommand();
            queryCmd.Transaction = currentTx;
            queryCmd.CommandText = """
                SELECT "SettingKey", "Value"
                FROM "SYSTEM_SETTINGS"
                WHERE "SettingKey" IN ('proofOfLife.frequencyDays', 'proofOfLife.gracePeriodDays')
                """;
            await using var reader = await queryCmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var key = reader.IsDBNull(0) ? null : reader.GetString(0);
                var rawValue = reader.IsDBNull(1) ? null : reader.GetString(1);
                if (!int.TryParse(rawValue, out var parsed) || parsed <= 0) continue;

                if (string.Equals(key, "proofOfLife.frequencyDays", StringComparison.Ordinal))
                    frequencyDays = parsed;
                else if (string.Equals(key, "proofOfLife.gracePeriodDays", StringComparison.Ordinal))
                    gracePeriodDays = parsed;
            }

            return (frequencyDays, gracePeriodDays);
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }

    public Task<DateTime> ConfirmLife(int ownerId, DateTime now, CancellationToken ct)
        => ConfirmLife(ownerId, now, 30, 7, ct);

    public async Task<DateTime> ConfirmLife(int ownerId, DateTime now, int frequencyDays, int gracePeriodDays, CancellationToken ct)
    {
        if (frequencyDays is < 1 or > 3650 || gracePeriodDays is < 0 or > 3650)
            throw new InvalidOperationException("Proof-of-life schedule is invalid.");

        // PostgreSQL: khoá dòng USERS (FOR UPDATE) ở READ COMMITTED để các lần bấm của cùng một Owner chạy tuần tự và
        // câu truy vấn sau khi có khoá thấy dữ liệu mới nhất. Serializable sẽ báo lỗi 40001 thay vì chờ.
        var isolation = db.Database.IsNpgsql() ? IsolationLevel.ReadCommitted : IsolationLevel.Serializable;
        await using var transaction = await db.Database.BeginTransactionAsync(isolation, ct);
        // Serialize clicks for the same Owner by locking the user row (FOR UPDATE) on PostgreSQL.
        if (db.Database.IsNpgsql())
            _ = await db.Users.FromSqlInterpolated($"""SELECT * FROM "USERS" WHERE "UserId" = {ownerId} FOR UPDATE""").SingleAsync(ct);
        var proof = await db.ProofOfLives.Where(p => p.UserId == ownerId)
            .OrderByDescending(p => p.LastPingAt).ThenByDescending(p => p.CheckId).FirstOrDefaultAsync(ct);
        if (proof is null)
        {
            proof = new ProofOfLife { UserId = ownerId, FrequencyDays = frequencyDays, GracePeriodDays = gracePeriodDays, CreatedAt = now };
            db.ProofOfLives.Add(proof);
        }
        proof.FrequencyDays = frequencyDays;
        proof.GracePeriodDays = gracePeriodDays;
        // A request that waited for the lock must not move the clock backwards.
        if (proof.LastPingAt > now) now = proof.LastPingAt;
        proof.LastPingAt = now; proof.NextPingDue = now.AddDays(frequencyDays);
        proof.Status = "Active"; proof.MissedCount = 0; proof.UpdatedAt = now;
        db.AuditLogs.Add(new AuditLog { UserId = ownerId, Action = "ConfirmAlive", EntityType = "User", EntityId = ownerId, Result = "Success", Timestamp = now });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return now;
    }

    public Task<List<ProofOfLife>> ActiveProofOfLives(CancellationToken ct) => db.ProofOfLives
        .Include(p => p.User).ThenInclude(u => u.DigitalVaults)
        .Where(p => p.Status == "Active" || p.Status == "Warning")
        .ToListAsync(ct);

    public Task<bool> HasOwnerDeathRecord(int ownerId, CancellationToken ct) =>
        db.HandoverRequests.AsNoTracking().AnyAsync(r =>
            r.Vault.OwnerId == ownerId &&
            r.Status != "Cancelled" && r.Status != "Rejected" && r.Status != "Declined" &&
            db.AuditLogs.Any(a =>
                a.Action == "UploadDeathCertificate" && a.EntityType == "HandoverRequest" && a.EntityId == r.RequestId),
            ct);

    public Task<List<HandoverRequest>> OwnerDeathReports(int ownerId, CancellationToken ct) => db.HandoverRequests.AsNoTracking()
        .Include(r => r.HandoverDocuments).AsSplitQuery()
        .Where(r => r.Vault.OwnerId == ownerId && r.Status != "Cancelled" && r.Status != "Rejected" && r.Status != "Declined" && r.HandoverDocuments.Any())
        .ToListAsync(ct);

    public Task<List<HandoverOverviewRow>> Overview(int executor, int page, int size, string? status, int? ownerId, bool assignedOnly, CancellationToken ct)
    {
        var query = db.HandoverRequests.AsNoTracking().AsQueryable();
        if (status is not null) query = query.Where(r => r.Status == status);
        if (ownerId is not null) query = query.Where(r => r.Vault.OwnerId == ownerId);
        if (assignedOnly) query = query.Where(r => r.ExecutorId == executor && r.Vault.ExecutorAssignments.Any(a => a.ExecutorId == executor && (a.Status == "Active" || a.Status == "AutoAssigned")));
        return query.OrderByDescending(r => r.RequestId).Skip((page - 1) * size).Take(size)
            .Select(r => new HandoverOverviewRow(r.RequestId, r.VaultId, r.Vault.VaultName, r.Vault.OwnerId, r.Vault.Owner.FullName,
                r.ExecutorId, r.Executor.FullName, r.RequestType, r.Status, r.InitiatedAt, r.SubmittedAt, r.CompletedAt,
                r.ExecutorId == executor && r.Vault.ExecutorAssignments.Any(a => a.ExecutorId == executor && (a.Status == "Active" || a.Status == "AutoAssigned"))))
            .ToListAsync(ct);
    }

    public async Task<(int TotalCount, List<AdminHandoverRow> Items)> AdminHandovers(int page, int size, string? status, int? ownerId, CancellationToken ct)
    {
        var query = db.HandoverRequests.AsNoTracking().AsQueryable();
        if (status is not null) query = query.Where(r => r.Status == status);
        if (ownerId is not null) query = query.Where(r => r.Vault.OwnerId == ownerId);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(r => r.InitiatedAt).ThenByDescending(r => r.RequestId)
            .Skip((page - 1) * size).Take(size)
            .Select(r => new AdminHandoverRow(r.RequestId, r.VaultId, r.Vault.VaultName,
                r.Vault.OwnerId, r.Vault.Owner.FullName, r.ExecutorId, r.Executor.FullName,
                r.RequestType, r.Status, r.InitiatedAt, r.SubmittedAt, r.CompletedAt))
            .ToListAsync(ct);
        return (total, items);
    }
    public Task<List<HandoverRequest>> ApprovedOwnerRequests(int ownerId, CancellationToken ct) => db.HandoverRequests.AsNoTracking()
        .Include(r => r.HandoverDocuments).Include(r => r.LegalVerifications).AsSplitQuery()
        .Where(r => r.Vault.OwnerId == ownerId && (r.Status == "Approved" || r.Status == "In_Progress" || r.Status == "Completed") &&
            r.LegalVerifications.Any(v => v.Status == "Approved" && v.ReviewedAt != null))
        .OrderByDescending(r => r.RequestId).ToListAsync(ct);
    public Task<List<ExecutorAssignment>> ExecutorAssignments(int user, CancellationToken ct) => db.ExecutorAssignments.AsNoTracking()
        .Include(a => a.Vault).ThenInclude(v => v.Owner)
        .Where(a => a.ExecutorId == user && (a.Status == "Active" || a.Status == "AutoAssigned"))
        .OrderByDescending(a => a.AssignedAt).ToListAsync(ct);
    private IQueryable<DigitalVaultEntity> Vaults => db.DigitalVaults.Include(v => v.Owner).Include(v => v.ExecutorAssignments).ThenInclude(a => a.Executor).ThenInclude(u => u.Roles)
        .Include(v => v.HandoverRequests).Include(v => v.DigitalAssets).ThenInclude(a => a.AssetDocuments)
        .Include(v => v.DigitalAssets).ThenInclude(a => a.BeneficiaryAssignments).ThenInclude(b => b.Beneficiary).AsSplitQuery();
    public Task<DigitalVaultEntity?> VaultGraph(int id, CancellationToken ct) => Vaults.SingleOrDefaultAsync(v => v.VaultId == id, ct);
    public async Task<DigitalAsset?> AssetGraph(int id, CancellationToken ct)
    {
        var vaultId = await db.DigitalAssets.Where(a => a.AssetId == id).Select(a => (int?)a.VaultId).SingleOrDefaultAsync(ct);
        return vaultId is null ? null : (await VaultGraph(vaultId.Value, ct))?.DigitalAssets.SingleOrDefault(a => a.AssetId == id);
    }
    private IQueryable<HandoverRequest> Requests => db.HandoverRequests.Include(r => r.Executor).Include(r => r.Vault).ThenInclude(v => v.Owner)
        .Include(r => r.Vault).ThenInclude(v => v.ExecutorAssignments).Include(r => r.Vault).ThenInclude(v => v.DigitalAssets).ThenInclude(a => a.AssetDocuments)
        .Include(r => r.HandoverDocuments).Include(r => r.LegalVerifications).ThenInclude(v => v.Verifier)
        .Include(r => r.HandoverCases).ThenInclude(c => c.BeneficiaryReceipts)
        .Include(r => r.HandoverCases).ThenInclude(c => c.Assignment).ThenInclude(a => a.Asset)
        .Include(r => r.HandoverCases).ThenInclude(c => c.Assignment).ThenInclude(a => a.Beneficiary).AsSplitQuery();
    public Task<HandoverRequest?> RequestGraph(int id, CancellationToken ct) => Requests.SingleOrDefaultAsync(r => r.RequestId == id, ct);
    public Task<List<HandoverRequest>> UserRequests(int user, string kind, int page, int size, string? status, CancellationToken ct)
    {
        var query = kind switch { "Owner" => Requests.Where(r => r.Vault.OwnerId == user), "LegalVerifier" => Requests.Where(r => r.LegalVerifications.Any(v => v.VerifierId == user) && r.Vault.OwnerId != user && r.ExecutorId != user && !r.HandoverCases.Any(c => c.Assignment.BeneficiaryId == user)), _ => Requests.Where(r => r.ExecutorId == user && r.Vault.ExecutorAssignments.Any(a => a.ExecutorId == user && (a.Status == "Active" || a.Status == "AutoAssigned" || r.Status == "Declined"))) };
        if (status is not null) query = query.Where(r => r.Status == status);
        return query.OrderByDescending(r => r.RequestId).Skip((page - 1) * size).Take(size).ToListAsync(ct);
    }
    private IQueryable<HandoverCase> Cases => db.HandoverCases
        .Include(c => c.Request).ThenInclude(r => r.Vault).ThenInclude(v => v.Owner)
        .Include(c => c.Request).ThenInclude(r => r.Executor)
        .Include(c => c.Request).ThenInclude(r => r.LegalVerifications).ThenInclude(v => v.Verifier)
        .Include(c => c.Request).ThenInclude(r => r.HandoverDocuments)
        .Include(c => c.Assignment).ThenInclude(a => a.Beneficiary)
        .Include(c => c.Assignment).ThenInclude(a => a.Asset).ThenInclude(a => a.AssetDocuments)
        .Include(c => c.BeneficiaryReceipts)
        .AsSplitQuery();
    public Task<List<HandoverCase>> BeneficiaryCases(int user, int page, int size, CancellationToken ct) => Cases.Where(c => c.Assignment.BeneficiaryId == user && c.Assignment.Status == "Active" && c.Request.LegalVerifications.Any(v => v.Status == "Approved") && (c.Status == "In_Progress" || c.Status == "Completed" || c.Status == "Received")).OrderBy(c => c.HandoverId).Skip((page - 1) * size).Take(size).ToListAsync(ct);
    public Task<HandoverCase?> Case(int id, CancellationToken ct) => Cases.SingleOrDefaultAsync(c => c.HandoverId == id, ct);

    public Task<List<AuditLog>> HandoverHistoryAuditLogs(int requestId, int vaultId, int[] assetDocumentIds, CancellationToken ct) =>
        db.AuditLogs.AsNoTracking()
            .Include(a => a.User)
            .Where(a =>
                (a.EntityType == "HandoverRequest" && a.EntityId == requestId) ||
                (a.EntityType == "DigitalVault" && a.EntityId == vaultId && a.Action == "DeadManSwitchTriggered") ||
                (assetDocumentIds.Length > 0 && a.EntityType == "AssetDocument" && a.EntityId != null && assetDocumentIds.Contains(a.EntityId.Value)))
            .OrderBy(a => a.Timestamp)
            .ThenBy(a => a.LogId)
            .ToListAsync(ct);
    public Task<List<Notification>> Notifications(int user, int page, int size, CancellationToken ct) => db.Notifications.Where(n => n.UserId == user).OrderByDescending(n => n.NotificationId).Skip((page - 1) * size).Take(size).ToListAsync(ct);
    public Task<Notification?> Notification(int user, int id, CancellationToken ct) => db.Notifications.SingleOrDefaultAsync(n => n.UserId == user && n.NotificationId == id, ct);

    public Task<bool> HasOpenDisputeForAsset(int assetId, CancellationToken ct) =>
        db.Disputes.AsNoTracking().AnyAsync(d => d.AssetId == assetId && d.Status == "Open", ct);

    public Task<bool> HasOpenDisputeByUserOnAsset(int assetId, int userId, CancellationToken ct) =>
        db.Disputes.AsNoTracking().AnyAsync(d => d.AssetId == assetId && d.RaisedBy == userId && d.Status == "Open", ct);

    private IQueryable<Dispute> DisputeQuery => db.Disputes
        .Include(d => d.RaisedByNavigation)
        .Include(d => d.ResolvedByNavigation)
        .Include(d => d.Asset).ThenInclude(a => a.BeneficiaryAssignments).ThenInclude(b => b.Beneficiary)
        .Include(d => d.Request).ThenInclude(r => r.Vault)
        .Include(d => d.Request).ThenInclude(r => r.LegalVerifications)
        .Include(d => d.Request).ThenInclude(r => r.HandoverCases).ThenInclude(c => c.Assignment)
        .AsSplitQuery();

    public Task<List<Dispute>> AssetDisputes(int assetId, CancellationToken ct) =>
        DisputeQuery.AsNoTracking()
            .Where(d => d.AssetId == assetId)
            .OrderByDescending(d => d.CreatedAt)
            .ThenByDescending(d => d.DisputeId)
            .ToListAsync(ct);

    public Task<List<Dispute>> LegalDisputes(int verifierUserId, string? status, CancellationToken ct)
    {
        var query = DisputeQuery.AsNoTracking()
            .Where(d =>
                d.Request.LegalVerifications.Any(v => v.VerifierId == verifierUserId) &&
                d.Request.Vault.OwnerId != verifierUserId &&
                d.Request.ExecutorId != verifierUserId &&
                !d.Request.HandoverCases.Any(c => c.Assignment.BeneficiaryId == verifierUserId));

        if (status is not null)
        {
            query = query.Where(d => d.Status == status);
        }

        return query
            .OrderBy(d => d.Status == "Open" ? 0 : 1)
            .ThenByDescending(d => d.CreatedAt)
            .ThenByDescending(d => d.DisputeId)
            .ToListAsync(ct);
    }

    public Task<Dispute?> DisputeGraph(int disputeId, CancellationToken ct) =>
        DisputeQuery.SingleOrDefaultAsync(d => d.DisputeId == disputeId, ct);

    public void AddDispute(Dispute dispute) => db.Disputes.Add(dispute);
}
