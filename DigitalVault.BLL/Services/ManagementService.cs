using System.ComponentModel.DataAnnotations;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Extensions;
using DigitalVault.BLL.Security;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;
using DigitalVault.DAL.Storage;
using VaultEntity = global::DigitalVault.DAL.Entities.DigitalVault;

namespace DigitalVault.BLL.Services;

public sealed class ManagementService(
    IVaultRepository repository,
    IWorkflowRepository workflow,
    IDocumentStore store,
    DocumentProtection protection,
    ISystemSettingsService? settings = null,
    ISigningKeyRepository? signingKeys = null,
    IOtpSender? mailSender = null)
{
    private static bool Assigned(ExecutorAssignment a) => a.Status is "Active" or "AutoAssigned";
    public async Task<VaultExecutorDto> OwnerVaultExecutor(int user, int vaultId, CancellationToken ct)
    {
        var vault = await Owned(user, vaultId, ct);
        var active = vault.ExecutorAssignments.Where(Assigned).ToArray();
        if (active.Length > 1) throw new WorkflowException(409, "Kho đang có nhiều người thi hành cùng hiệu lực, cần quản trị viên chỉnh lại.");
        var assignment = active.SingleOrDefault() ?? vault.ExecutorAssignments.OrderByDescending(a => a.AssignedAt).ThenByDescending(a => a.ExecutorAssignmentId).FirstOrDefault()
            ?? throw new WorkflowException(404, "Không tìm thấy phân công người thi hành.");
        return new(vaultId, assignment.ExecutorId, assignment.Executor.FullName, assignment.Status, DateTime.SpecifyKind(assignment.AssignedAt, DateTimeKind.Utc));
    }

    public async Task RevokeExecutor(int user, int vaultId, CancellationToken ct)
    {
        var vault = await Owned(user, vaultId, ct);
        await HandoverEvidence.EnsureOwnerNotDeceased(user, workflow, store, protection, ct);
        if (vault.Status != "Active" || vault.HandoverRequests.Any(r => r.Status is not ("Pending_Executor" or "Cancelled" or "Declined")))
            throw new WorkflowException(409, "Không thể thu hồi người thi hành khi hồ sơ bàn giao đã được nhận hoặc đang xử lý.");
        var active = vault.ExecutorAssignments.Where(Assigned).ToArray();
        if (active.Length == 0) throw new WorkflowException(404, "Kho chưa có người thi hành đang hiệu lực.");
        if (active.Length > 1) throw new WorkflowException(409, "Kho đang có nhiều người thi hành cùng hiệu lực, cần quản trị viên chỉnh lại.");
        foreach (var request in vault.HandoverRequests.Where(r => r.Status == "Pending_Executor"))
        {
            var graph = await workflow.RequestGraph(request.RequestId, ct) ?? throw new WorkflowException(404, "Không tìm thấy hồ sơ.");
            graph.Status = "Cancelled";
            foreach (var item in graph.HandoverCases) item.Status = "Cancelled";
            Audit(user, "CancelHandover", "HandoverRequest", graph.RequestId);
        }
        active[0].Status = "Revoked"; Touch(vault);
        Audit(user, "RevokeExecutor", "DigitalVault", vaultId);
        Notify(active[0].ExecutorId, "Assignment", "Vault assignment revoked", "The Owner revoked your vault assignment.");
        await repository.Save(ct);
    }

    private async Task<HandoverDto[]> OwnerHandoverDetails(int owner, HandoverRequest[] requests, CancellationToken ct)
    {
        var ids = requests.Where(r => r.Status == "Declined").Select(r => r.RequestId).ToArray();
        var declines = ids.Length == 0 ? new Dictionary<int, OwnerDeclineRow>() : (await workflow.OwnerDeclines(owner, ids, ct)).ToDictionary(r => r.RequestId);
        var hasDeathRecord = await workflow.HasOwnerDeathRecord(owner, ct);
        var result = new HandoverDto[requests.Length];
        for (var i = 0; i < requests.Length; i++)
        {
            var r = requests[i];
            var dto = Map(r);
            var deathDoc = await HandoverEvidence.FindDeathCertificate(r, store, protection, ct);
            if ((deathDoc is not null || (hasDeathRecord && r.Status is not ("Cancelled" or "Rejected" or "Declined"))) && dto.Documents.Count > 0)
            {
                var targetId = deathDoc?.HandoverDocumentId ?? dto.Documents[0].DocumentId;
                dto = dto with
                {
                    Documents = dto.Documents.Select(d => d.DocumentId == targetId ? d with { Purpose = "DeathCertificate" } : d).ToArray()
                };
            }
            if (declines.TryGetValue(r.RequestId, out var decline))
            {
                var prefix = $"Handover #{r.RequestId}: ";
                dto = dto with
                {
                    DeclineReason = decline.Message?.StartsWith(prefix, StringComparison.Ordinal) == true ? decline.Message[prefix.Length..] : null,
                    DeclinedAt = decline.DeclinedAt is { } date ? DateTime.SpecifyKind(date, DateTimeKind.Utc) : null
                };
            }
            result[i] = dto;
        }
        return result;
    }

    public async Task<ExecutorDetailDto> OwnerExecutorDetail(int user, int executorId, int? vaultId, CancellationToken ct)
    {
        await Require(user, ct, VaultService.OwnerRole);
        if (executorId <= 0 || vaultId is <= 0) throw new WorkflowException(400, "Mã người thi hành và mã kho phải là số dương.");
        var vault = vaultId is null ? null : await Owned(user, vaultId.Value, ct);
        var executor = await repository.User(executorId, ct);
        if (executor is null || executor.UserId == user || executor.Status != "Active" ||
            !executor.Roles.Any(r => r.RoleName == VaultService.ExecutorRole) || executor.Authentications.Any(a => a.LockedUntil > DateTime.UtcNow) ||
            (vault is not null && vault.DigitalAssets.Any(a => a.BeneficiaryAssignments.Any(b => b.Status == "Active" && b.BeneficiaryId == executorId))) ||
            await HandoverEvidence.IsUserDeceased(executorId, workflow, store, protection, ct))
            throw new WorkflowException(404, "Không tìm thấy người thi hành đủ điều kiện.");
        return new(executor.UserId, executor.FullName, VaultService.ExecutorRole, executor.Status, DateTime.SpecifyKind(executor.CreatedAt, DateTimeKind.Utc));
    }

    public async Task<HandoverDto> AcceptRequest(int user, int id, CancellationToken ct)
    {
        var request = await OperatorRequest(user, id, ct);
        if (request.Status != "Pending_Executor") throw new WorkflowException(409, "Chỉ nhận được hồ sơ đang chờ người thi hành.");
        if (request.Vault.Status != "Active") throw new WorkflowException(409, "Kho không còn hoạt động.");
        Ready(request.Vault);
        request.Status = "Draft"; Touch(request.Vault);
        Audit(user, "AcceptHandover", "HandoverRequest", id);
        Notify(request.Vault.OwnerId, "Handover", "Executor đã tiếp nhận hồ sơ bàn giao", "Executor được giao đã tiếp nhận hồ sơ bàn giao của bạn.");
        await repository.Save(ct); return Map(request);
    }

    public async Task<HandoverDto> DeclineRequest(int user, int id, DeclineHandoverInput input, CancellationToken ct)
    {
        Validate(input);
        if (string.IsNullOrWhiteSpace(input.Reason)) throw new WorkflowException(400, "Cần nhập lý do từ chối.");
        var request = await OperatorRequest(user, id, ct);
        if (request.Status != "Pending_Executor") throw new WorkflowException(409, "Chỉ từ chối được hồ sơ đang chờ người thi hành.");
        request.Status = "Declined";
        foreach (var item in request.HandoverCases) item.Status = "Cancelled";
        foreach (var assignment in request.Vault.ExecutorAssignments.Where(a => a.ExecutorId == user && Assigned(a))) assignment.Status = "Revoked";
        Touch(request.Vault);
        Audit(user, "DeclineHandover", "HandoverRequest", id);
        Notify(request.Vault.OwnerId, "Handover", "Executor declined handover", $"Handover #{id}: {input.Reason.Trim()}");
        await repository.Save(ct); return Map(request);
    }

    public async Task<PageDto<ExecutorOptionDto>> OwnerExecutorOptions(int user, int page, int size, string? search, int? vaultId, CancellationToken ct)
    {
        await Require(user, ct, VaultService.OwnerRole);
        Paging(page, size);
        if (search?.Length > 100 || vaultId is <= 0) throw new WorkflowException(400, "Từ khoá tối đa 100 ký tự và mã kho phải là số dương.");
        if (vaultId is not null) _ = await Owned(user, vaultId.Value, ct);
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var rows = await workflow.ExecutorOptions(user, vaultId, search, page, size, DateTime.UtcNow, ct);
        return new(page, size, rows.Select(r => new ExecutorOptionDto(r.UserId, r.FullName)).ToArray());
    }

    private async Task<(int FrequencyDays, int GracePeriodDays)> GetProofOfLifeScheduleAsync(CancellationToken ct)
    {
        if (settings is not null)
        {
            var freq = await settings.GetIntAsync(SystemSettingKeys.ProofOfLifeFrequencyDays, 30, ct);
            var grace = await settings.GetIntAsync(SystemSettingKeys.ProofOfLifeGracePeriodDays, 7, ct);
            return (freq, grace);
        }
        return await workflow.GetProofOfLifeScheduleAsync(ct);
    }

    private Task<int> MaxFileSizeMb(CancellationToken ct)
        => settings?.GetIntAsync(SystemSettingKeys.UploadMaxFileSizeMb, 10, ct) ?? Task.FromResult(10);

    public async Task<LifeConfirmationDto> LifeConfirmation(int user, CancellationToken ct)
    {
        await Require(user, ct, VaultService.OwnerRole);
        await ProcessOverdueProofOfLives(DateTime.UtcNow, ct);
        var (frequencyDays, gracePeriodDays) = await GetProofOfLifeScheduleAsync(ct);
        var lastConfirmedAliveAt = await LastConfirmedAlive(user, ct);
        var nextDueAt = lastConfirmedAliveAt?.AddDays(frequencyDays);
        var totalCheckIns = await workflow.CountLifeCheckInDays(user, ct);
        return new(user, lastConfirmedAliveAt, frequencyDays, gracePeriodDays, nextDueAt, totalCheckIns);
    }

    public async Task<int> ProcessOverdueProofOfLives(DateTime now, CancellationToken ct)
    {
        var proofs = await workflow.ActiveProofOfLives(ct);
        var (frequencyDays, gracePeriodDays) = await GetProofOfLifeScheduleAsync(ct);
        var triggeredCount = 0;
        var changed = false;

        foreach (var proof in proofs)
        {
            var nextDue = proof.LastPingAt.AddDays(frequencyDays);
            var graceEndsAt = nextDue.AddDays(gracePeriodDays);

            if (now > graceEndsAt)
            {
                proof.Status = "Triggered";
                proof.MissedCount = Math.Max(proof.MissedCount, 2);
                proof.UpdatedAt = now;
                changed = true;

                var activeVaults = proof.User?.DigitalVaults?.Where(v => v.Status == "Active").ToArray() ?? Array.Empty<VaultEntity>();
                foreach (var vaultSummary in activeVaults)
                {
                    try
                    {
                        _ = await CreateRequest(proof.UserId, vaultSummary.VaultId, ct, "DeadManSwitch");
                        Audit(proof.UserId, "DeadManSwitchTriggered", "DigitalVault", vaultSummary.VaultId);
                        Notify(proof.UserId, "ProofOfLife", "Đã kích hoạt bàn giao tự động", $"Kho '{vaultSummary.VaultName}' đã được tự động khởi tạo yêu cầu bàn giao do quá hạn tưới cây trong Vườn ký ức và hết thời gian ân hạn.");
                        triggeredCount++;
                    }
                    catch (WorkflowException)
                    {
                        // Kho chưa đủ điều kiện bàn giao (chưa có người thụ hưởng/tài liệu) hoặc đã có đơn bàn giao đang xử lý -> bỏ qua kho này
                    }
                }
            }
            else if (now > nextDue && proof.Status != "Warning")
            {
                proof.Status = "Warning";
                proof.MissedCount = Math.Max(proof.MissedCount, 1);
                proof.UpdatedAt = now;
                Notify(proof.UserId, "ProofOfLife", "Cảnh báo quá hạn tưới cây trong Vườn ký ức", "Bạn đã quá hạn tưới cây trong Vườn ký ức định kỳ. Vui lòng tưới cây trong Vườn ký ức trong thời gian ân hạn để tránh hệ thống tự động kích hoạt bàn giao.");
                changed = true;
            }
        }

        if (changed)
        {
            await repository.Save(ct);
        }

        return triggeredCount;
    }

    public async Task<LifeConfirmationDto> ConfirmAlive(int user, CancellationToken ct)
    {
        await Require(user, ct, VaultService.OwnerRole);
        if (await workflow.HasOwnerDeathRecord(user, ct))
            throw new WorkflowException(409, "Đã có hồ sơ báo tử hoặc hồ sơ bàn giao được xác nhận pháp lý. Cần giải quyết hồ sơ đó trước khi tưới cây trong Vườn ký ức.");
        foreach (var verified in await workflow.ApprovedOwnerRequests(user, ct))
            if (string.Equals(verified.RequestType, "DeadManSwitch", StringComparison.OrdinalIgnoreCase) ||
                await HandoverEvidence.FindDeathCertificate(verified, store, protection, ct) is not null)
                throw new WorkflowException(409, "Đã có hồ sơ bàn giao được xác nhận pháp lý. Cần giải quyết hồ sơ đó trước khi tưới cây trong Vườn ký ức.");
        foreach (var request in await workflow.OwnerDeathReports(user, ct))
            if (await HandoverEvidence.FindDeathCertificate(request, store, protection, ct) is not null)
                throw new WorkflowException(409, "Đã có hồ sơ báo tử hoặc hồ sơ bàn giao được xác nhận pháp lý. Cần giải quyết hồ sơ đó trước khi tưới cây trong Vườn ký ức.");

        var (frequencyDays, gracePeriodDays) = await GetProofOfLifeScheduleAsync(ct);
        var now = DateTime.SpecifyKind(await workflow.ConfirmLife(user, DateTime.UtcNow, frequencyDays, gracePeriodDays, ct), DateTimeKind.Utc);
        var totalCheckIns = await workflow.CountLifeCheckInDays(user, ct);
        return new(user, now, frequencyDays, gracePeriodDays, now.AddDays(frequencyDays), totalCheckIns);
    }

    private async Task<DateTime?> LastConfirmedAlive(int ownerId, CancellationToken ct)
    {
        var timestamp = await workflow.LastLifeConfirmation(ownerId, ct);
        return timestamp is null ? null : DateTime.SpecifyKind(timestamp.Value, DateTimeKind.Utc);
    }

    public async Task<PageDto<HandoverOverviewDto>> ExecutorOverview(int user, int page, int size, string? status, int? ownerId, bool assignedOnly, CancellationToken ct)
    {
        await Require(user, ct, VaultService.ExecutorRole); Paging(page, size); ValidateStatus(status);
        if (ownerId is <= 0) throw new WorkflowException(400, "Mã chủ sở hữu phải là số dương.");
        var rows = await workflow.Overview(user, page, size, status, ownerId, assignedOnly, ct);
        return new(page, size, rows.Select(r => new HandoverOverviewDto(r.RequestId, r.VaultId, r.VaultName,
            new(r.OwnerId, r.OwnerName), r.ExecutorId, r.ExecutorName, r.RequestType, r.Status, r.InitiatedAt,
            r.SubmittedAt, r.CompletedAt, r.IsAssignedToMe)).ToArray());
    }

    public async Task<AdminHandoverPageDto> AdminHandovers(int admin, int page, int size, string? status, int? ownerId, CancellationToken ct)
    {
        await Require(admin, ct, VaultService.AdminRole);
        Paging(page, size);
        ValidateStatus(status);
        if (ownerId is <= 0) throw new WorkflowException(400, "Mã chủ sở hữu phải là số dương.");
        var result = await workflow.AdminHandovers(page, size, status, ownerId, ct);
        var items = result.Items.Select(r => new AdminHandoverItemDto(r.RequestId, r.VaultId, r.VaultName,
            new(r.OwnerId, r.OwnerName), r.ExecutorId, r.ExecutorName, r.RequestType, r.Status,
            DateTime.SpecifyKind(r.InitiatedAt, DateTimeKind.Utc),
            r.SubmittedAt is null ? null : DateTime.SpecifyKind(r.SubmittedAt.Value, DateTimeKind.Utc),
            r.CompletedAt is null ? null : DateTime.SpecifyKind(r.CompletedAt.Value, DateTimeKind.Utc))).ToArray();
        return new(page, size, result.TotalCount, items);
    }

    private static void ValidateStatus(string? status)
    {
        if (status is not null && status is not ("Pending_Executor" or "Declined" or "Draft" or "Cancelled" or "Pending_Legal" or "Additional_Info" or "Rejected" or "Approved" or "In_Progress" or "Completed"))
            throw new WorkflowException(400, "Trạng thái hồ sơ dùng để lọc không hợp lệ.");
    }
    public async Task<PageDto<ExecutorAssignmentDto>> ExecutorAssignments(int user, int page, int size, CancellationToken ct)
    {
        await Require(user, ct, VaultService.ExecutorRole);
        Paging(page, size);
        var all = (await workflow.ExecutorAssignments(user, ct)).Select(a => new ExecutorAssignmentDto(a.VaultId, user, a.Status, a.AssignedAt)
        { VaultName = a.Vault.VaultName, Owner = new(a.Vault.OwnerId, a.Vault.Owner.FullName) }).ToArray();
        var items = all.Skip((page - 1) * size).Take(size).ToArray();
        return new PageDto<ExecutorAssignmentDto>(page, size, items);
    }
    private static void Validate(object input)
    {
        if (!Validator.TryValidateObject(input, new ValidationContext(input), new List<ValidationResult>(), true)) throw new WorkflowException(400, "Thông tin nhập không hợp lệ.");
    }
    private async Task<User> Require(int userId, CancellationToken ct, params string[] roles)
    {
        var user = await repository.User(userId, ct);
        if (user is null || user.Status != "Active" || user.Authentications.Any(a => a.LockedUntil > DateTime.UtcNow) || !user.Roles.Any(r => roles.Contains(r.RoleName)))
            throw new WorkflowException(403, "Tài khoản không có vai trò cần thiết để thực hiện thao tác này.");
        return user;
    }
    private async Task<VaultEntity> Owned(int user, int id, CancellationToken ct)
    {
        await Require(user, ct, VaultService.OwnerRole);
        var v = await workflow.VaultGraph(id, ct);
        return v is not null && v.OwnerId == user ? v : throw new WorkflowException(404, "Không tìm thấy kho.");
    }
    private async Task<(DigitalAsset Asset, User Account)> AssetWithUser(int user, int id, CancellationToken ct)
    {
        var account = await Require(user, ct, VaultService.OwnerRole);
        var a = await workflow.AssetGraph(id, ct);
        return a is not null && a.Vault.OwnerId == user ? (a, account) : throw new WorkflowException(404, "Không tìm thấy tài sản.");
    }
    private async Task<DigitalAsset> Asset(int user, int id, CancellationToken ct) =>
        (await AssetWithUser(user, id, ct)).Asset;
    private static void Mutable(VaultEntity v)
    {
        if (v.Status != "Active" || v.HandoverRequests.Any(r => r.Status != "Cancelled" && r.Status != "Declined"))
            throw new WorkflowException(409, "Kho đã đóng hoặc đang có hồ sơ bàn giao nên không thể thay đổi.");
    }
    private static void Active(DigitalAsset a)
    {
        Mutable(a.Vault);
        if (a.Status != "Active") throw new WorkflowException(409, "Tài sản không còn hoạt động.");
    }
    private static void Touch(VaultEntity v) => v.UpdatedAt = RecordVersion.Next(v.UpdatedAt);
    private void Audit(int user, string action, string type, int id) => repository.Add(new AuditLog { UserId = user, Action = action, EntityType = type, EntityId = id, Result = "Success", Timestamp = DateTime.UtcNow });
    private void Notify(int user, string type, string title, string message) => repository.Add(new Notification { UserId = user, Type = type, Title = title, Message = message, CreatedAt = DateTime.UtcNow });
    private static HandoverDto Map(HandoverRequest r) => r.ToDto();
    private static AssignmentDto Map(BeneficiaryAssignment a) => new(a.AssignmentId, a.AssetId, a.BeneficiaryId, a.Beneficiary.FullName, a.Allocation, a.Status, a.Relationship);
    private static ReceiptDto Map(BeneficiaryReceipt r) => new(r.ReceiptId, r.HandoverId, r.BeneficiaryId, r.Status, r.ConfirmationNote, r.ConfirmedAt);
    public async Task<VaultDto> UpdateVault(int user, int id, CreateVaultInput input, CancellationToken ct)
    {
        Validate(input); var v = await Owned(user, id, ct);
        await HandoverEvidence.EnsureOwnerNotDeceased(user, workflow, store, protection, ct);
        Mutable(v);
        v.VaultName = input.Name.Trim(); v.Description = input.Description?.Trim(); Touch(v);
        Audit(user, "UpdateVault", "DigitalVault", id); await repository.Save(ct); return new(id, v.VaultName, v.Description, v.Status);
    }
    public async Task CloseVault(int user, int id, CancellationToken ct)
    {
        var v = await Owned(user, id, ct);
        await HandoverEvidence.EnsureOwnerNotDeceased(user, workflow, store, protection, ct);
        Mutable(v); v.Status = "Closed"; Touch(v);
        Audit(user, "CloseVault", "DigitalVault", id); await repository.Save(ct);
    }
    public async Task<AssetDto> UpdateAsset(int user, int id, UpdateAssetInput input, CancellationToken ct)
    {
        Validate(input); var a = await Asset(user, id, ct);
        await HandoverEvidence.EnsureOwnerNotDeceased(user, workflow, store, protection, ct);
        Active(a);
        var assetType = await repository.AssetTypeByCode(input.Type.Trim(), ct);
        if (assetType is null || !assetType.IsActive)
            throw new WorkflowException(400, "Loại tài sản không hợp lệ hoặc đã ngừng hoạt động.");
        a.AssetName = input.Name.Trim(); a.AssetType = assetType.Code; a.Description = input.Description?.Trim(); a.UpdatedAt = RecordVersion.Next(a.UpdatedAt); Touch(a.Vault);
        Audit(user, "UpdateAsset", "DigitalAsset", id); await repository.Save(ct);
        return new(id, a.AssetName, a.AssetType, a.Description, a.Status, a.AssetDocuments.Where(d => d.Status != "Revoked").Select(d => new DocumentDto(d.DocumentId, d.FileName, d.FileType, d.IsEncrypted)).ToArray());
    }
    public async Task RevokeAsset(int user, int id, CancellationToken ct)
    {
        var a = await Asset(user, id, ct);
        await HandoverEvidence.EnsureOwnerNotDeceased(user, workflow, store, protection, ct);
        Active(a); a.Status = "Revoked"; a.UpdatedAt = RecordVersion.Next(a.UpdatedAt); Touch(a.Vault);
        Audit(user, "RevokeAsset", "DigitalAsset", id); await repository.Save(ct);
    }
    public async Task<PageDto<AssignmentDto>> Allocations(int user, int id, int page, int size, CancellationToken ct)
    {
        Paging(page, size);
        var all = (await Asset(user, id, ct)).BeneficiaryAssignments.Select(Map).ToArray();
        var items = all.Skip((page - 1) * size).Take(size).ToArray();
        return new PageDto<AssignmentDto>(page, size, items);
    }
    public async Task<AssignmentDto> ChangeAllocation(int user, int id, int assignmentId, AllocationInput? input, CancellationToken ct)
    {
        var a = await Asset(user, id, ct);
        await HandoverEvidence.EnsureOwnerNotDeceased(user, workflow, store, protection, ct);
        Active(a);
        var b = a.BeneficiaryAssignments.SingleOrDefault(x => x.AssignmentId == assignmentId) ?? throw new WorkflowException(404, "Không tìm thấy phân bổ.");
        if (b.Status != "Active") throw new WorkflowException(409, "Phân bổ này không còn hiệu lực.");
        if (input is not null)
        {
            Validate(input);
            var recipient = await repository.User(b.BeneficiaryId, ct);
            if (recipient is null || recipient.Status != "Active" || recipient.UserId == user ||
                await HandoverEvidence.IsUserDeceased(b.BeneficiaryId, workflow, store, protection, ct))
                throw new WorkflowException(409, "Tài khoản người nhận hiện không sử dụng được.");
            var relationship = RelationshipHelper.NormalizeOrThrow(input.Relationship);
            b.Relationship = relationship;
            b.Allocation = 100m;
        }
        else b.Status = "Revoked";
        b.UpdatedAt = DateTime.UtcNow; a.UpdatedAt = RecordVersion.Next(a.UpdatedAt); Touch(a.Vault);
        Audit(user, input is null ? "RevokeAllocation" : "UpdateAllocation", "BeneficiaryAssignment", assignmentId);
        Notify(b.BeneficiaryId, "Allocation", "Thông tin đồng sở hữu tài sản đã thay đổi", "Chủ sở hữu kho đã cập nhật mối quan hệ hoặc thu hồi quyền thừa kế tài sản số của bạn.");
        await repository.Save(ct); return Map(b);
    }
    public async Task<PageDto<ManagedDocumentDto>> Documents(int user, int asset, int page, int size, CancellationToken ct)
    {
        Paging(page, size);
        var all = (await Asset(user, asset, ct)).AssetDocuments.Select(d => new ManagedDocumentDto(d.DocumentId, d.FileName, d.FileType, d.IsEncrypted, d.Status)).ToArray();
        var items = all.Skip((page - 1) * size).Take(size).ToArray();
        return new PageDto<ManagedDocumentDto>(page, size, items);
    }
    private async Task<(User Account, AssetDocument Document, DocumentContent Content)> ReadOwnerDocumentAsync(int user, int asset, int document, CancellationToken ct)
    {
        var (a, account) = await AssetWithUser(user, asset, ct);
        var d = a.AssetDocuments.SingleOrDefault(d => d.DocumentId == document && d.Status != "Revoked") ?? throw new WorkflowException(404, "Không tìm thấy giấy tờ.");
        if (await workflow.HasOpenDisputeForAsset(asset, ct))
            throw new WorkflowException(409, "Tài sản đang có khiếu nại chưa được giải quyết, tạm thời không thể tải tài liệu.");
        var content = await Read(d.StoragePath, ct);
        return (account, d, content);
    }
    public async Task<DocumentContent> OwnerDocument(int user, int asset, int document, CancellationToken ct)
    {
        var (_, d, content) = await ReadOwnerDocumentAsync(user, asset, document, ct);
        Audit(user, "DownloadDocument", "AssetDocument", d.DocumentId);
        await repository.Save(ct);
        return content;
    }
    public async Task<DocumentDeliveryDto> DeliverOwnerDocument(int user, int asset, int document, CancellationToken ct)
    {
        var (account, d, content) = await ReadOwnerDocumentAsync(user, asset, document, ct);
        var delivery = await VaultService.DeliverDocumentByEmailAsync(mailSender, account.Email, content, ct);
        Audit(user, "DownloadDocument", "AssetDocument", d.DocumentId);
        await repository.Save(ct);
        return delivery;
    }
    public async Task RevokeDocument(int user, int asset, int document, CancellationToken ct)
    {
        var a = await Asset(user, asset, ct);
        await HandoverEvidence.EnsureOwnerNotDeceased(user, workflow, store, protection, ct);
        Active(a);
        var d = a.AssetDocuments.SingleOrDefault(d => d.DocumentId == document) ?? throw new WorkflowException(404, "Không tìm thấy giấy tờ.");
        if (d.Status == "Revoked") throw new WorkflowException(409, "Giấy tờ đã được thu hồi trước đó.");
        d.Status = "Revoked"; a.UpdatedAt = RecordVersion.Next(a.UpdatedAt); Touch(a.Vault);
        Audit(user, "RevokeDocument", "AssetDocument", document); await repository.Save(ct);
    }
    private async Task<DocumentContent> Read(string path, CancellationToken ct)
    {
        var content = await protection.Read(store, path, ct);
        bool? sigValid = (content.Signature is null || content.Signature.Length == 0)
            ? null
            : protection.Verify(content.File.Content, content.Signature, content.SignerId, content.SignerPublicKey);
        return new(content.File.FileName, content.File.FileType, content.File.Content, sigValid, content.Purpose);
    }

    private async Task<string?> VerifySignerSignatureAsync(byte[] content, byte[]? signature, int signer, CancellationToken ct)
    {
        var signerPublicKey = signingKeys is null
            ? null
            : (await signingKeys.GetActiveByUserIdAsync(signer, ct))?.PublicKeyPem;

        if (!protection.Accepts(content, signature, signer, signerPublicKey))
        {
            throw new WorkflowException(400, "Bạn chưa tạo khóa ký hoặc chữ ký không khớp.");
        }

        return signature is { Length: > 0 } ? signerPublicKey : null;
    }
    public async Task AssignExecutor(int user, int vault, ExecutorInput input, CancellationToken ct)
    {
        Validate(input); var v = await Owned(user, vault, ct);
        await HandoverEvidence.EnsureOwnerNotDeceased(user, workflow, store, protection, ct);
        Mutable(v);
        await Require(input.ExecutorId, ct, VaultService.ExecutorRole);
        if (input.ExecutorId == user || v.DigitalAssets.Any(a => a.BeneficiaryAssignments.Any(b => b.Status == "Active" && b.BeneficiaryId == input.ExecutorId))) throw new WorkflowException(400, "Người thi hành không được là chủ sở hữu hoặc người thụ hưởng.");
        if (await HandoverEvidence.IsUserDeceased(input.ExecutorId, workflow, store, protection, ct))
            throw new WorkflowException(409, "Tài khoản Người thi hành đã có hồ sơ báo tử kèm giấy chứng tử, không thể chỉ định.");
        foreach (var a in v.ExecutorAssignments.Where(Assigned)) a.Status = "Revoked";
        repository.Add(new ExecutorAssignment { VaultId = vault, ExecutorId = input.ExecutorId, Status = "Active", AssignedAt = DateTime.UtcNow }); Touch(v);
        Notify(input.ExecutorId, "Assignment", "Kho được giao cho Executor", "Một chủ sở hữu đã phân công bạn làm Người thi hành cho kho di sản. Vui lòng kiểm tra danh sách phân công để xử lý quy trình bàn giao khi cần.");
        Audit(user, "AssignExecutor", "DigitalVault", vault); await repository.Save(ct);
    }
    private static void Ready(VaultEntity v)
    {
        var assets = v.DigitalAssets.Where(a => a.Status == "Active").ToArray();
        if (assets.Length == 0) throw new WorkflowException(409, "Kho chưa có tài sản nào đang hoạt động.");
        var missing = new List<string>();
        foreach (var a in assets)
        {
            var reasons = new List<string>();
            if (!a.AssetDocuments.Any(d => d.Status == "Active")) reasons.Add("thiếu giấy tờ");
            if (!a.BeneficiaryAssignments.Any(b => b.Status == "Active")) reasons.Add("chưa có người thụ hưởng");
            if (reasons.Count > 0) missing.Add($"\"{a.AssetName}\" {string.Join(", ", reasons)}");
        }
        if (missing.Count > 0) throw new WorkflowException(409, $"Chưa lập được hồ sơ: {string.Join("; ", missing)}.");
        if (assets.Any(a => a.BeneficiaryAssignments.Any(b => b.Status == "Active" && b.Beneficiary.Status != "Active"))) throw new WorkflowException(409, "Có người thụ hưởng đang bị khoá hoặc ngừng hoạt động.");
    }
    private HandoverRequest NewRequest(int actor, VaultEntity v, int executor, string requestType = "Inheritance")
    {
        Ready(v); Touch(v);
        var request = new HandoverRequest { VaultId = v.VaultId, Vault = v, ExecutorId = executor, RequestType = requestType, Status = "Pending_Executor", InitiatedAt = DateTime.UtcNow };
        foreach (var a in v.DigitalAssets.Where(a => a.Status == "Active"))
            foreach (var b in a.BeneficiaryAssignments.Where(b => b.Status == "Active")) request.HandoverCases.Add(new HandoverCase { AssignmentId = b.AssignmentId, Assignment = b, Status = "Pending" });
        repository.Add(request); Audit(actor, "CreateHandover", "DigitalVault", v.VaultId);
        Notify(executor, "Handover", "Có hồ sơ bàn giao mới được giao cho bạn", "Một hồ sơ bàn giao di sản đã được giao cho bạn xử lý.");
        return request;
    }
    public async Task<HandoverDto> CreateRequest(int user, int vault, CancellationToken ct, string requestType = "Inheritance")
    {
        var v = await Owned(user, vault, ct);
        await HandoverEvidence.EnsureOwnerNotDeceased(user, workflow, store, protection, ct);
        Mutable(v); Ready(v);
        var existing = v.ExecutorAssignments.Where(Assigned).ToArray();
        if (existing.Length > 1) throw new WorkflowException(409, "Kho đang có nhiều người thi hành cùng hiệu lực, cần quản trị viên chỉnh lại.");
        int executor;
        if (existing.Length == 1) { executor = existing[0].ExecutorId; await Require(executor, ct, VaultService.ExecutorRole); }
        else
        {
            var candidates = (await repository.UsersByRole(VaultService.ExecutorRole, ct)).Where(u => u.Status == "Active" && u.Roles.Any(r => r.RoleName == VaultService.ExecutorRole) && !u.Authentications.Any(a => a.LockedUntil > DateTime.UtcNow) && u.UserId != user && !v.DigitalAssets.Any(a => a.BeneficiaryAssignments.Any(b => b.Status == "Active" && b.BeneficiaryId == u.UserId))).ToArray();
            if (candidates.Length == 0) throw new WorkflowException(503, "Hiện chưa có người thi hành phù hợp. Cần tạo tài khoản người thi hành không trùng với chủ sở hữu và người thụ hưởng rồi thử lại.");
            executor = candidates[System.Security.Cryptography.RandomNumberGenerator.GetInt32(candidates.Length)].UserId;
            await Require(executor, ct, VaultService.ExecutorRole);
            repository.Add(new ExecutorAssignment { VaultId = vault, ExecutorId = executor, Status = "AutoAssigned", AssignedAt = DateTime.UtcNow });
            Audit(user, "AutoAssignExecutor", "DigitalVault", vault);
        }
        if (executor == v.OwnerId || v.DigitalAssets.Any(a => a.BeneficiaryAssignments.Any(b => b.Status == "Active" && b.BeneficiaryId == executor)))
            throw new WorkflowException(409, "Người thi hành được chỉ định không được là chủ sở hữu hoặc người thụ hưởng.");
        var r = NewRequest(user, v, executor, requestType); r.Executor = await Require(executor, ct, VaultService.ExecutorRole);
        await repository.Save(ct); return Map(r);
    }
    public async Task<HandoverDto> CreateAssignedRequest(int user, int vault, CancellationToken ct)
    {
        await Require(user, ct, VaultService.ExecutorRole);
        var v = await workflow.VaultGraph(vault, ct) ?? throw new WorkflowException(404, "Không tìm thấy kho được phân công.");
        var assignments = v.ExecutorAssignments.Where(Assigned).ToArray();
        if (assignments.Length != 1 || assignments[0].ExecutorId != user) throw new WorkflowException(404, "Không tìm thấy kho được phân công.");
        if (v.OwnerId == user || v.DigitalAssets.Any(a => a.BeneficiaryAssignments.Any(b => b.Status == "Active" && b.BeneficiaryId == user)))
            throw new WorkflowException(403, "Người thi hành không được là chủ sở hữu hoặc người thụ hưởng.");
        Mutable(v); Ready(v);
        var request = NewRequest(user, v, user, "DeadManSwitch"); request.Status = "Draft";
        Audit(user, "AcceptHandover", "DigitalVault", vault);
        await repository.Save(ct); return Map(request);
    }
    public static void Paging(int page, int size) { if (page < 1 || page > 100000 || size is < 1 or > 100) throw new WorkflowException(400, "Số trang phải từ 1 và mỗi trang từ 1 đến 100 mục."); }
    public async Task<PageDto<HandoverDto>> Requests(int user, string kind, int page, int size, string? status, CancellationToken ct)
    {
        await Require(user, ct, kind == "Operator" ? new[] { VaultService.ExecutorRole } : new[] { kind }); Paging(page, size);
        ValidateStatus(status);
        var requests = (await workflow.UserRequests(user, kind, page, size, status, ct)).ToArray();
        return new(page, size, kind == "Owner" ? await OwnerHandoverDetails(user, requests, ct) : requests.Select(Map).ToArray());
    }
    public async Task<HandoverRequest> OperatorRequest(int user, int id, CancellationToken ct)
    {
        await Require(user, ct, VaultService.ExecutorRole);
        var r = await workflow.RequestGraph(id, ct);
        if (r is null || r.ExecutorId != user || !r.Vault.ExecutorAssignments.Any(a => a.ExecutorId == user && (Assigned(a) || r.Status == "Declined"))) throw new WorkflowException(404, "Không tìm thấy hồ sơ được phân công.");
        if (r.Vault.OwnerId == user || r.HandoverCases.Any(c => c.Assignment.BeneficiaryId == user)) throw new WorkflowException(403, "Người thi hành không được là chủ sở hữu hoặc người thụ hưởng.");
        return r;
    }
    public async Task<OwnerLifeStatusDto> ExecutorOwnerStatus(int user, int id, CancellationToken ct) => await OwnerStatus(await OperatorRequest(user, id, ct), ct);
    public async Task<OwnerLifeStatusDto> LegalOwnerStatus(int user, int id, CancellationToken ct) => await OwnerStatus((await Legal(user, id, ct)).Request, ct);
    private async Task<OwnerLifeStatusDto> OwnerStatus(HandoverRequest request, CancellationToken ct)
    {
        var ownerId = request.Vault.OwnerId; var ownerName = request.Vault.Owner?.FullName ?? "";
        var lastConfirmedAlive = await LastConfirmedAlive(ownerId, ct);
        foreach (var verified in await workflow.ApprovedOwnerRequests(ownerId, ct))
        {
            var death = await HandoverEvidence.FindDeathCertificate(verified, store, protection, ct);
            if (death is null) continue;
            var approval = verified.LegalVerifications.Where(v => v.Status == "Approved" && v.ReviewedAt != null).OrderByDescending(v => v.ReviewedAt).First();
            return new(ownerId, ownerName, "ConfirmedDeceased", request.RequestId, verified.RequestId, death.HandoverDocumentId, approval.VerifierId, approval.ReviewedAt) { LastConfirmedAliveAt = lastConfirmedAlive };
        }
        var evidence = request.Status == "Cancelled" ? null : await HandoverEvidence.FindDeathCertificate(request, store, protection, ct);
        var state = evidence is null ? "NotConfirmed" : request.Status == "Rejected" ? "Rejected" : "ReportedDeceased";
        return new(ownerId, ownerName, state, request.RequestId, evidence is null ? null : request.RequestId, evidence?.HandoverDocumentId, null, null) { LastConfirmedAliveAt = lastConfirmedAlive };
    }
    private static IReadOnlyList<LegalHistoryDto> History(HandoverRequest r) => r.LegalVerifications.OrderByDescending(v => v.SubmittedAt).ThenByDescending(v => v.VerificationId)
        .Select(v => new LegalHistoryDto(v.VerificationId, r.RequestId, v.VerifierId, v.Verifier?.FullName ?? "", v.Status, v.Comment, v.SubmittedAt, v.ReviewedAt)).ToArray();
    public async Task<IReadOnlyList<LegalHistoryDto>> ExecutorHistory(int user, int id, CancellationToken ct) => History(await OperatorRequest(user, id, ct));
    public async Task<IReadOnlyList<LegalHistoryDto>> LegalHistory(int user, int id, CancellationToken ct) => History((await Legal(user, id, ct)).Request);
    private async Task<IReadOnlyList<DocumentDto>> EvidenceMetadata(HandoverRequest request, CancellationToken ct)
    {
        var result = new List<DocumentDto>();
        var verifications = request.LegalVerifications.OrderBy(v => v.SubmittedAt).ToList();
        foreach (var d in request.HandoverDocuments)
        {
            int? verificationId = verifications.Count > 0
                ? (verifications.FirstOrDefault(v => v.SubmittedAt >= d.CreatedAt.AddSeconds(-10)) ?? verifications.Last()).VerificationId
                : null;
            try
            {
                var content = await Read(d.StoragePath, ct);
                result.Add(new(d.HandoverDocumentId, d.FileName, d.FileType, d.IsEncrypted, content.SignatureValid, content.Purpose, d.CreatedAt, verificationId));
            }
            catch (WorkflowException ex) when (ex.StatusCode == 503)
            {
                result.Add(new(d.HandoverDocumentId, d.FileName, d.FileType, d.IsEncrypted, false, null, d.CreatedAt, verificationId));
            }
        }
        return result;
    }
    public async Task<IReadOnlyList<DocumentDto>> ExecutorDocuments(int user, int id, CancellationToken ct) => await EvidenceMetadata(await OperatorRequest(user, id, ct), ct);
    public async Task<IReadOnlyList<DocumentDto>> LegalDocuments(int user, int id, CancellationToken ct) => await EvidenceMetadata((await Legal(user, id, ct)).Request, ct);
    public async Task<IReadOnlyList<VerifierOptionDto>> LegalVerifiers(int user, int id, CancellationToken ct)
    {
        var r = await OperatorRequest(user, id, ct);
        return (await repository.UsersByRole(VaultService.VerifierRole, ct)).Where(v => v.UserId != user && v.UserId != r.Vault.OwnerId &&
            !r.HandoverCases.Any(c => c.Assignment.BeneficiaryId == v.UserId))
            .Select(v => new VerifierOptionDto(v.UserId, v.FullName)).ToArray();
    }
    public async Task<HandoverDto> OwnerRequest(int user, int id, CancellationToken ct)
    {
        await Require(user, ct, VaultService.OwnerRole);
        var r = await workflow.RequestGraph(id, ct);
        if (r is null || r.Vault.OwnerId != user) throw new WorkflowException(404, "Không tìm thấy hồ sơ.");
        return (await OwnerHandoverDetails(user, new[] { r }, ct))[0];
    }
    public async Task Cancel(int user, int id, CancellationToken ct)
    {
        await OwnerRequest(user, id, ct);
        await HandoverEvidence.EnsureOwnerNotDeceased(user, workflow, store, protection, ct);
        var r = (await workflow.RequestGraph(id, ct))!;
        if (r.Status is not ("Pending_Executor" or "Draft" or "Rejected")) throw new WorkflowException(409, "Chỉ huỷ được hồ sơ đang chờ người thi hành, bản nháp hoặc đã bị từ chối.");
        r.Status = "Cancelled"; foreach (var c in r.HandoverCases) c.Status = "Cancelled"; Touch(r.Vault);
        Audit(user, "CancelHandover", "HandoverRequest", id); await repository.Save(ct);
    }
    private async Task<(HandoverRequest Request, LegalVerification Verification, User Account)> LegalWithUser(int user, int id, CancellationToken ct)
    {
        var account = await Require(user, ct, VaultService.VerifierRole);
        var r = await workflow.RequestGraph(id, ct) ?? throw new WorkflowException(404, "Không tìm thấy hồ sơ.");
        var verification = r.LegalVerifications.Where(v => v.VerifierId == user).OrderByDescending(v => v.SubmittedAt).ThenByDescending(v => v.VerificationId).FirstOrDefault();
        if (verification is null) throw new WorkflowException(404, "Không tìm thấy hồ sơ thẩm định được phân công.");
        if (r.ExecutorId == user || r.Vault.OwnerId == user || r.HandoverCases.Any(c => c.Assignment.BeneficiaryId == user)) throw new WorkflowException(403, "Người thẩm định có liên quan đến hồ sơ nên không được thẩm định.");
        return (r, verification, account);
    }
    private async Task<(HandoverRequest Request, LegalVerification Verification)> Legal(int user, int id, CancellationToken ct)
    {
        var (r, v, _) = await LegalWithUser(user, id, ct);
        return (r, v);
    }
    public async Task<(HandoverDto Request, ReviewDto Verification)> LegalDetail(int user, int id, CancellationToken ct)
    {
        var (r, v) = await Legal(user, id, ct);
        var docs = await EvidenceMetadata(r, ct);
        return (Map(r) with { Documents = docs }, new(v.VerificationId, id, user, v.Status, v.Comment, v.SubmittedAt, v.ReviewedAt));
    }
    public async Task<PageDto<LegalAssetDto>> LegalAssets(int user, int id, int page, int size, CancellationToken ct)
    {
        var (request, _) = await Legal(user, id, ct);
        Paging(page, size);
        var assetIds = request.HandoverCases.Select(c => c.Assignment.AssetId).ToHashSet();
        var scopedAssets = request.Vault.DigitalAssets.Where(a => assetIds.Contains(a.AssetId)).OrderBy(a => a.AssetId)
            .Skip((page - 1) * size).Take(size).ToArray();
        var items = new LegalAssetDto[scopedAssets.Length];
        for (var i = 0; i < scopedAssets.Length; i++)
        {
            var a = scopedAssets[i];
            var docs = a.AssetDocuments.Where(d => d.Status != "Revoked").OrderBy(d => d.DocumentId).ToArray();
            var docDtos = new ManagedDocumentDto[docs.Length];
            for (var j = 0; j < docs.Length; j++)
            {
                var d = docs[j];
                bool? sigValid = null;
                try { sigValid = (await Read(d.StoragePath, ct)).SignatureValid; }
                catch { sigValid = false; }
                docDtos[j] = new ManagedDocumentDto(d.DocumentId, d.FileName, d.FileType, d.IsEncrypted, d.Status, sigValid);
            }
            items[i] = new LegalAssetDto(a.AssetId, a.AssetName, a.AssetType, a.Description, a.Status, docDtos);
        }
        return new(page, size, items);
    }

    private async Task<(User Account, HandoverDocument Document, DocumentContent Content)> ReadLegalDocumentAsync(int user, int id, int document, bool assetDocument, CancellationToken ct)
    {
        var (r, _, account) = await LegalWithUser(user, id, ct);
        if (assetDocument)
        {
            _ = r.Vault.DigitalAssets.Where(a => r.HandoverCases.Any(c => c.Assignment.AssetId == a.AssetId)).SelectMany(a => a.AssetDocuments).SingleOrDefault(d => d.DocumentId == document && d.Status != "Revoked") ?? throw new WorkflowException(404, "Không tìm thấy giấy tờ.");
            throw new WorkflowException(403, "Nội dung tệp đính kèm của tài sản được niêm phong bảo mật, chỉ Chủ sở hữu và Người thụ hưởng hợp pháp mới được phép giải mã tải về.");
        }
        var doc = r.HandoverDocuments.SingleOrDefault(d => d.HandoverDocumentId == document) ?? throw new WorkflowException(404, "Không tìm thấy giấy tờ.");
        var content = await Read(doc.StoragePath, ct);
        return (account, doc, content);
    }

    public async Task<DocumentContent> LegalDocument(int user, int id, int document, bool assetDocument, CancellationToken ct)
    {
        var (_, doc, content) = await ReadLegalDocumentAsync(user, id, document, assetDocument, ct);
        Audit(user, "DownloadDocument", "HandoverDocument", doc.HandoverDocumentId);
        await repository.Save(ct);
        return content;
    }

    public async Task<DocumentDeliveryDto> DeliverLegalDocument(int user, int id, int document, bool assetDocument, CancellationToken ct)
    {
        var (account, doc, content) = await ReadLegalDocumentAsync(user, id, document, assetDocument, ct);
        var delivery = await VaultService.DeliverDocumentByEmailAsync(mailSender, account.Email, content, ct);
        Audit(user, "DownloadDocument", "HandoverDocument", doc.HandoverDocumentId);
        await repository.Save(ct);
        return delivery;
    }
    public async Task<ReviewDto> Review(int user, int id, string decision, ReviewInput input, UploadFile? file = null, byte[]? signature = null, CancellationToken ct = default)
    {
        Validate(input); if (string.IsNullOrWhiteSpace(input.Comment)) throw new WorkflowException(400, "Cần nhập nhận xét thẩm định.");
        if (decision is not ("Approved" or "Rejected" or "Additional_Info")) throw new WorkflowException(400, "Quyết định thẩm định không hợp lệ.");
        var (r, v) = await Legal(user, id, ct);
        if (r.Status != "Pending_Legal" || v.Status != "Pending" || r.LegalVerifications.Where(x => x.Status == "Pending").Any(x => x.VerifierId != user)) throw new WorkflowException(409, "Hồ sơ không còn chờ bạn thẩm định.");
        string? signerPublicKey = null;
        if (decision is "Approved" or "Rejected" && (file is not null || signature is not null))
        {
            if (file is null || (signature is null && protection.SignatureRequired))
                throw new WorkflowException(400, "Vui lòng tải lên tệp quyết định thẩm định kèm chữ ký số (.sig).");
            ValidateReceiptFile(file, await MaxFileSizeMb(ct));
            signerPublicKey = await VerifySignerSignatureAsync(file.Content, signature, user, ct);
        }
        if (decision == "Approved")
        {
            await Require(r.ExecutorId, ct, VaultService.ExecutorRole);
            if (!r.Vault.ExecutorAssignments.Any(a => a.ExecutorId == r.ExecutorId && Assigned(a))) throw new WorkflowException(409, "Phân công người thi hành không còn hiệu lực.");
            await HandoverEvidence.RequireDeathCertificate(r, store, protection, ct);
            if (r.Vault.Status != "Active" || r.HandoverCases.Count == 0 || !r.HandoverDocuments.Any() || r.HandoverCases.Any(c => c.Assignment.Status != "Active" || c.Assignment.Beneficiary.Status != "Active")) throw new WorkflowException(409, "Hồ sơ cần có minh chứng, kho đang hoạt động và các phân bổ còn hiệu lực.");
            var caseAssets = r.Vault.DigitalAssets.Where(a => r.HandoverCases.Any(c => c.Assignment.AssetId == a.AssetId)).ToArray();
            if (caseAssets.Length != r.HandoverCases.Select(c => c.Assignment.AssetId).Distinct().Count() || caseAssets.Any(a => a.Status != "Active" || !a.AssetDocuments.Any(d => d.Status == "Active")))
                throw new WorkflowException(409, "Mỗi tài sản bàn giao phải còn hoạt động và có giấy tờ đã ký.");
            foreach (var d in r.Vault.DigitalAssets.Where(a => r.HandoverCases.Any(c => c.Assignment.AssetId == a.AssetId)).SelectMany(a => a.AssetDocuments).Where(d => d.Status is "Active" or "Pending_Legal"))
            {
                var content = await Read(d.StoragePath, ct);
                if (d.Status == "Active" && (content.SignatureValid ?? !protection.SignatureRequired) != true) throw new WorkflowException(409, "Chữ ký số trên giấy tờ của chủ sở hữu không còn hợp lệ.");
            }
            foreach (var d in r.HandoverDocuments) _ = await Read(d.StoragePath, ct);
            r.Status = "Approved";
            if (string.Equals(r.RequestType, "DeadManSwitch", StringComparison.OrdinalIgnoreCase) ||
                await HandoverEvidence.FindDeathCertificate(r, store, protection, ct) is not null)
            {
                Audit(user, "ConfirmOwnerDeceased", "User", r.Vault.OwnerId);
            }
            foreach (var c in r.HandoverCases) c.Status = "In_Progress";
            foreach (var d in r.Vault.DigitalAssets.Where(a => r.HandoverCases.Any(c => c.Assignment.AssetId == a.AssetId)).SelectMany(a => a.AssetDocuments).Where(d => d.Status == "Pending_Legal")) d.Status = "Active";
            foreach (var recipient in r.HandoverCases.Select(c => c.Assignment.BeneficiaryId).Distinct()) Notify(recipient, "Inheritance", "Di sản thừa kế đã sẵn sàng", "Hồ sơ bàn giao di sản đã được duyệt pháp lý. Vui lòng xác thực danh tính để kiểm tra tài sản thừa kế được phân bổ cho bạn.");
        }
        else r.Status = decision == "Additional_Info" ? "Additional_Info" : "Rejected";
        string? storedPath = null;
        if (decision is "Approved" or "Rejected" && file is not null)
        {
            var purpose = decision == "Approved" ? "LegalApproval" : "LegalRejection";
            var protectedBytes = protection.Encrypt(new ProtectedDocument(file, user, signature, purpose, SignerPublicKey: signerPublicKey));
            storedPath = await store.Write(protectedBytes, ct);
            repository.Add(new HandoverDocument
            {
                RequestId = r.RequestId,
                FileName = Path.GetFileName(file.FileName),
                FileType = file.FileType,
                StoragePath = storedPath,
                IsEncrypted = true,
                UploadedBy = user,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
        }
        try
        {
            v.Status = decision; v.Comment = input.Comment.Trim(); v.ReviewedAt = DateTime.UtcNow; Touch(r.Vault);
            var reviewDecisionLabel = decision switch
            {
                "Approved" => "Đã phê duyệt",
                "Additional_Info" => "Yêu cầu bổ sung thông tin",
                _ => "Bị từ chối / Yêu cầu bổ sung"
            };
            Audit(user, "LegalReview", "LegalVerification", v.VerificationId);
            Notify(r.ExecutorId, "LegalReview", $"Kết quả thẩm định pháp lý hồ sơ #{id}: {reviewDecisionLabel}", $"Hồ sơ #{id} ({reviewDecisionLabel}): {v.Comment}");
            await repository.Save(ct); return new(v.VerificationId, id, user, v.Status, v.Comment, v.SubmittedAt, v.ReviewedAt);
        }
        catch
        {
            if (storedPath is not null) await store.Delete(storedPath);
            throw;
        }
    }
    public async Task<PageDto<CaseDto>> Cases(int user, int page, int size, CancellationToken ct)
    {
        await Require(user, ct, VaultService.BeneficiaryRole); Paging(page, size);
        return new(page, size, (await workflow.BeneficiaryCases(user, page, size, ct)).Select(c => new CaseDto(c.HandoverId, c.Assignment.AssetId, user, c.Status)).ToArray());
    }
    private async Task<(HandoverCase Case, User Account)> BeneficiaryCaseWithUser(int user, int id, CancellationToken ct)
    {
        var account = await Require(user, ct, VaultService.BeneficiaryRole); var c = await workflow.Case(id, ct);
        return c is not null && c.Assignment.BeneficiaryId == user && c.Assignment.Status == "Active" && c.Request.LegalVerifications.Any(v => v.Status == "Approved") && c.Status is "In_Progress" or "Completed" or "Received" ? (c, account) : throw new WorkflowException(404, "Không tìm thấy hồ sơ thừa kế.");
    }
    private async Task<HandoverCase> BeneficiaryCase(int user, int id, CancellationToken ct) =>
        (await BeneficiaryCaseWithUser(user, id, ct)).Case;
    public async Task<CaseDto> CaseDetail(int user, int id, CancellationToken ct) { var c = await BeneficiaryCase(user, id, ct); return new(id, c.Assignment.AssetId, user, c.Status); }
    private async Task<(User Account, HandoverDocument Document, DocumentContent Content)> ReadCaseDocumentAsync(int user, int id, int document, CancellationToken ct)
    {
        var (c, account) = await BeneficiaryCaseWithUser(user, id, ct);
        var d = c.Request.HandoverDocuments.SingleOrDefault(d => d.HandoverDocumentId == document) ?? throw new WorkflowException(404, "Không tìm thấy giấy tờ.");
        if (await workflow.HasOpenDisputeForAsset(c.Assignment.AssetId, ct))
            throw new WorkflowException(409, "Tài sản đang có khiếu nại chưa được giải quyết, tạm thời không thể tải tài liệu.");
        var content = await Read(d.StoragePath, ct);
        return (account, d, content);
    }
    public async Task<DocumentContent> CaseDocument(int user, int id, int document, CancellationToken ct)
    {
        var (_, d, content) = await ReadCaseDocumentAsync(user, id, document, ct);
        Audit(user, "DownloadDocument", "HandoverDocument", d.HandoverDocumentId);
        await repository.Save(ct);
        return content;
    }
    public async Task<DocumentDeliveryDto> DeliverCaseDocument(int user, int id, int document, CancellationToken ct)
    {
        var (account, d, content) = await ReadCaseDocumentAsync(user, id, document, ct);
        var delivery = await VaultService.DeliverDocumentByEmailAsync(mailSender, account.Email, content, ct);
        Audit(user, "DownloadDocument", "HandoverDocument", d.HandoverDocumentId);
        await repository.Save(ct);
        return delivery;
    }
    public async Task<IReadOnlyList<DocumentDto>> CaseDocuments(int user, int id, CancellationToken ct) =>
        await EvidenceMetadata((await BeneficiaryCase(user, id, ct)).Request, ct);
    public async Task<HandoverCertificateDto> CaseCertificate(int user, int id, CancellationToken ct)
    {
        var c = await BeneficiaryCase(user, id, ct);
        var asset = c.Assignment.Asset;
        var activeDocs = asset.AssetDocuments
            .Where(d => d.Status == "Active")
            .OrderBy(d => d.DocumentId)
            .ToArray();

        var documents = new List<CertificateDocumentDto>(activeDocs.Length);
        foreach (var d in activeDocs)
        {
            try
            {
                var protectedDoc = await protection.Read(store, d.StoragePath, ct);
                if (protectedDoc.Sha256 is null)
                {
                    documents.Add(new CertificateDocumentDto(d.FileName, null, null));
                }
                else
                {
                    var recomputed = DocumentProtection.ComputeSha256(protectedDoc.File.Content);
                    var intact = string.Equals(recomputed, protectedDoc.Sha256, StringComparison.OrdinalIgnoreCase);
                    documents.Add(new CertificateDocumentDto(d.FileName, protectedDoc.Sha256, intact));
                }
            }
            catch (WorkflowException ex) when (ex.StatusCode == 409)
            {
                documents.Add(new CertificateDocumentDto(d.FileName, null, false));
            }
        }

        static DateTime ToUtc(DateTime dt) => dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
        };

        var auditLogs = await workflow.HandoverHistoryAuditLogs(
            c.RequestId,
            c.Request.VaultId,
            activeDocs.Select(d => d.DocumentId).ToArray(),
            ct);

        var history = new List<CertificateHistoryDto>();
        var isDeadManTriggered = string.Equals(c.Request.RequestType, "DeadManSwitch", StringComparison.OrdinalIgnoreCase) &&
            auditLogs.Any(a => a.EntityType == "DigitalVault" && a.EntityId == c.Request.VaultId && a.Action == "DeadManSwitchTriggered");

        history.Add(isDeadManTriggered
            ? new CertificateHistoryDto("Kích hoạt bàn giao tự động", "Hệ thống", ToUtc(c.Request.InitiatedAt))
            : new CertificateHistoryDto("Khởi tạo yêu cầu bàn giao", c.Request.Vault.Owner?.FullName ?? "", ToUtc(c.Request.InitiatedAt)));

        foreach (var log in auditLogs.Where(a => a.EntityType == "HandoverRequest" && a.EntityId == c.RequestId))
        {
            if (log.Action == "AcceptHandover")
            {
                history.Add(new CertificateHistoryDto(
                    "Người thi hành tiếp nhận hồ sơ bàn giao",
                    log.User?.FullName ?? c.Request.Executor?.FullName ?? "",
                    ToUtc(log.Timestamp)));
            }
            else if (log.Action == "StartHandover")
            {
                history.Add(new CertificateHistoryDto(
                    "Bắt đầu bàn giao tài sản",
                    log.User?.FullName ?? c.Request.Executor?.FullName ?? "",
                    ToUtc(log.Timestamp)));
            }
        }

        foreach (var lv in c.Request.LegalVerifications)
        {
            history.Add(new CertificateHistoryDto(
                "Gửi yêu cầu thẩm định pháp lý",
                c.Request.Executor?.FullName ?? "",
                ToUtc(lv.SubmittedAt)));

            if (lv.ReviewedAt is { } reviewedAt)
            {
                var action = lv.Status switch
                {
                    "Approved" => "Thẩm định pháp lý chấp thuận",
                    "Rejected" => "Thẩm định pháp lý từ chối",
                    "Additional_Info" => "Thẩm định pháp lý yêu cầu bổ sung",
                    _ => "Thẩm định pháp lý"
                };
                history.Add(new CertificateHistoryDto(action, lv.Verifier?.FullName ?? "", ToUtc(reviewedAt)));
            }
        }

        var rawCompletedAt = c.CompletedAt ?? c.Request.CompletedAt;
        if (rawCompletedAt is { } completedAt)
        {
            history.Add(new CertificateHistoryDto(
                "Hoàn tất bàn giao tài sản",
                c.Request.Executor?.FullName ?? "",
                ToUtc(completedAt)));
        }

        foreach (var receipt in c.BeneficiaryReceipts)
        {
            history.Add(new CertificateHistoryDto(
                "Người thụ hưởng xác nhận đã nhận tài sản",
                c.Assignment.Beneficiary?.FullName ?? "",
                ToUtc(receipt.ConfirmedAt)));
        }

        foreach (var dl in auditLogs.Where(a => a.EntityType == "AssetDocument" && a.Action == "DownloadDocument"))
        {
            history.Add(new CertificateHistoryDto(
                "Xem/Tải tài liệu tài sản",
                dl.User?.FullName ?? "",
                ToUtc(dl.Timestamp)));
        }

        var orderedHistory = history.OrderBy(h => h.At).ToArray();
        var receivedAt = c.BeneficiaryReceipts
            .OrderByDescending(r => r.ConfirmedAt)
            .Select(r => (DateTime?)ToUtc(r.ConfirmedAt))
            .FirstOrDefault();

        Audit(user, "ViewHandoverCertificate", "HandoverCase", id);
        await repository.Save(ct);

        return new HandoverCertificateDto(
            id,
            asset.AssetName,
            c.Assignment.Beneficiary?.FullName ?? "",
            rawCompletedAt is null ? null : ToUtc(rawCompletedAt.Value),
            receivedAt,
            documents,
            orderedHistory);
    }
    public async Task<ReceiptDto> Receipt(int user, int id, CancellationToken ct)
    {
        var c = await BeneficiaryCase(user, id, ct);
        return Map(c.BeneficiaryReceipts.SingleOrDefault(r => r.BeneficiaryId == user) ?? throw new WorkflowException(404, "Không tìm thấy biên nhận."));
    }
    private static void ValidateReceiptFile(UploadFile file, int maxMb)
    {
        if (file.Content.Length > (long)maxMb * 1024 * 1024) throw new WorkflowException(413, $"Tệp vượt quá {maxMb} MB.");
        if (file.Content.Length == 0 || string.IsNullOrWhiteSpace(file.FileName) || file.FileName.Length > 255 || file.FileName is "." or ".." || file.FileName.Any(char.IsControl) || file.FileName.IndexOfAny(new[] { '/', '\\', '\0' }) >= 0)
            throw new WorkflowException(400, $"Cần tệp có nội dung, tối đa {maxMb} MB và tên tệp hợp lệ.");
        if (file.FileType.Length > 50 || !new[] { "application/pdf", "image/png", "image/jpeg", "text/plain" }.Contains(file.FileType))
            throw new WorkflowException(400, "Chỉ hỗ trợ tệp PDF, PNG, JPEG và văn bản thuần.");
        var bytes = file.Content;
        var valid = file.FileType switch
        {
            "application/pdf" => bytes.AsSpan().StartsWith("%PDF-"u8),
            "image/png" => bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
            "image/jpeg" => bytes.Length >= 3 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255,
            _ => !bytes.Contains((byte)0)
        };
        if (!valid) throw new WorkflowException(400, "Nội dung tệp không khớp với định dạng khai báo.");
        if (file.FileType == "text/plain")
        {
            try { var text = new System.Text.UTF8Encoding(false, true).GetString(bytes); if (text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'))) throw new WorkflowException(400, "Nội dung văn bản không hợp lệ."); }
            catch (System.Text.DecoderFallbackException) { throw new WorkflowException(400, "Tệp văn bản phải dùng mã hoá UTF-8."); }
        }
    }
    public async Task<ReceiptDto> ConfirmReceipt(int user, int id, ReceiptInput input, UploadFile file, byte[]? signature, CancellationToken ct)
    {
        Validate(input); var c = await BeneficiaryCase(user, id, ct);
        if (await workflow.HasOpenDisputeForAsset(c.Assignment.AssetId, ct))
            throw new WorkflowException(409, "Tài sản đang có khiếu nại chưa được giải quyết, tạm thời không thể xác nhận nhận di sản.");
        if (c.Status != "Completed" || c.Request.Status != "Completed" || c.BeneficiaryReceipts.Any()) throw new WorkflowException(409, "Chỉ xác nhận được hồ sơ đã hoàn tất và chưa nhận.");
        ValidateReceiptFile(file, await MaxFileSizeMb(ct));
        var signerPublicKey = await VerifySignerSignatureAsync(file.Content, signature, user, ct);
        var protectedBytes = protection.Encrypt(new ProtectedDocument(file, user, signature, "BeneficiaryReceipt", SignerPublicKey: signerPublicKey));
        var path = await store.Write(protectedBytes, ct);
        try
        {
            repository.Add(new HandoverDocument
            {
                RequestId = c.RequestId,
                FileName = Path.GetFileName(file.FileName),
                FileType = file.FileType,
                StoragePath = path,
                IsEncrypted = true,
                UploadedBy = user,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
            var receipt = new BeneficiaryReceipt { HandoverId = id, BeneficiaryId = user, Status = "Confirmed", ConfirmationNote = input.Note?.Trim(), ConfirmedAt = DateTime.UtcNow };
            repository.Add(receipt); c.Status = "Received"; Touch(c.Request.Vault);
            Audit(user, "ConfirmReceipt", "HandoverCase", id); Notify(c.Request.ExecutorId, "Receipt", "Người thụ hưởng đã xác nhận nhận di sản", "Người thụ hưởng đã xác nhận nhận đầy đủ tài sản từ hồ sơ bàn giao.");
            await repository.Save(ct); return Map(receipt);
        }
        catch { await store.Delete(path); throw; }
    }
    public async Task<PageDto<NotificationDto>> Notifications(int user, int page, int size, CancellationToken ct)
    {
        Paging(page, size); var rows = await workflow.Notifications(user, page, size, ct); return new(page, size, rows.Select(LocalizeNotification).ToArray());
    }
    private static NotificationDto LocalizeNotification(Notification n)
    {
        var (title, message) = n.Title switch
        {
            "Beneficiary designated" => ("Bạn đã được chỉ định làm người thụ hưởng", "Một chủ sở hữu kho di sản đã chỉ định bạn làm người thụ hưởng tài sản số. Quyền truy cập sẽ được mở sau khi hồ sơ bàn giao được duyệt pháp lý và xác thực danh tính."),
            "Allocation changed" => ("Thông tin đồng sở hữu tài sản đã thay đổi", "Chủ sở hữu kho đã cập nhật mối quan hệ hoặc thu hồi quyền thừa kế tài sản số của bạn."),
            "Vault assigned" => ("Kho được giao cho Executor", "Một chủ sở hữu đã phân công bạn làm Người thi hành cho kho di sản. Vui lòng kiểm tra danh sách phân công để xử lý quy trình bàn giao khi cần."),
            "Vault assignment revoked" => ("Phân công Executor đã bị thu hồi", "Phân công Executor của bạn với kho này đã bị thu hồi."),
            "Handover assigned" => ("Có hồ sơ bàn giao mới được giao cho bạn", "Một hồ sơ bàn giao di sản đã được giao cho bạn xử lý."),
            "Executor accepted handover" => ("Executor đã tiếp nhận hồ sơ bàn giao", "Executor được giao đã tiếp nhận hồ sơ bàn giao của bạn."),
            "Legal review assigned" => ("Có hồ sơ mới cần thẩm định pháp lý", "Một hồ sơ bàn giao di sản đang chờ bạn thẩm định pháp lý độc lập."),
            "Legal review updated" => ("Đã có kết quả thẩm định pháp lý", "Hồ sơ bàn giao bạn phụ trách đã có kết quả thẩm định pháp lý. Vui lòng kiểm tra chi tiết hồ sơ."),
            "Inheritance available" => ("Di sản thừa kế đã sẵn sàng", "Hồ sơ bàn giao di sản đã được duyệt pháp lý. Vui lòng xác thực danh tính để kiểm tra tài sản thừa kế được phân bổ cho bạn."),
            "Handover completed" => ("Bàn giao di sản đã hoàn tất", "Người thi hành đã hoàn tất bàn giao di sản của bạn. Vui lòng kiểm tra tài sản thừa kế và xác nhận đã nhận."),
            "Receipt confirmed" => ("Người thụ hưởng đã xác nhận nhận di sản", "Người thụ hưởng đã xác nhận nhận đầy đủ tài sản từ hồ sơ bàn giao."),
            _ => (n.Title, n.Message)
        };
        return new(n.NotificationId, n.Type, title, message, n.IsRead, n.CreatedAt);
    }
    public async Task ReadNotification(int user, int id, CancellationToken ct)
    {
        var n = await workflow.Notification(user, id, ct) ?? throw new WorkflowException(404, "Không tìm thấy thông báo."); n.IsRead = true; await repository.Save(ct);
    }

    private Task<int> DisputeReviewDaysAsync(CancellationToken ct)
        => settings?.GetIntAsync(SystemSettingKeys.DisputeReviewDays, 7, ct) ?? Task.FromResult(7);

    private static DateTime NormalizeUtc(DateTime dt) => dt.Kind switch
    {
        DateTimeKind.Utc => dt,
        DateTimeKind.Local => dt.ToUniversalTime(),
        _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
    };

    private static DisputeDto MapDispute(Dispute d, int reviewDays)
    {
        var createdAt = NormalizeUtc(d.CreatedAt);
        var dueAt = createdAt.AddDays(reviewDays);
        var activeAssignments = d.Asset.BeneficiaryAssignments
            .Where(b => b.Status == "Active")
            .ToArray();
        var raiserAssignment = activeAssignments.FirstOrDefault(b => b.BeneficiaryId == d.RaisedBy)
            ?? d.Asset.BeneficiaryAssignments
                .OrderByDescending(b => b.UpdatedAt)
                .FirstOrDefault(b => b.BeneficiaryId == d.RaisedBy);
        var relationship = raiserAssignment?.Relationship ?? "Other";
        var tier = RelationshipHelper.GetTier(relationship);
        var coOwners = activeAssignments
            .OrderBy(b => RelationshipHelper.GetTier(b.Relationship))
            .ThenBy(b => b.AssignmentId)
            .Select(b => new DisputeCoOwnerDto(
                b.Beneficiary.FullName,
                b.Relationship,
                RelationshipHelper.GetTier(b.Relationship)))
            .ToArray();

        return new DisputeDto(
            d.DisputeId,
            d.RequestId,
            d.AssetId,
            d.Asset.AssetName,
            d.RaisedByNavigation.FullName,
            relationship,
            tier,
            d.Reason,
            d.Status,
            d.Resolution,
            createdAt,
            dueAt,
            coOwners);
    }

    public async Task<DisputeDto> CreateDispute(int user, int handoverId, CreateDisputeInput input, CancellationToken ct)
    {
        var c = await BeneficiaryCase(user, handoverId, ct);
        if (c.Assignment.BeneficiaryId != user || c.Assignment.Status != "Active")
            throw new WorkflowException(403, "Chỉ người thụ hưởng hợp lệ của tài sản mới được tạo khiếu nại.");

        Validate(input);
        var reason = input.Reason?.Trim() ?? "";
        if (string.IsNullOrEmpty(reason) || reason.Length > 2000)
            throw new WorkflowException(400, "Vui lòng nhập lý do khiếu nại (tối đa 2000 ký tự).");

        var assetId = c.Assignment.AssetId;
        if (await workflow.HasOpenDisputeByUserOnAsset(assetId, user, ct))
            throw new WorkflowException(409, "Bạn đã có một khiếu nại đang mở cho tài sản này.");

        var reviewDays = await DisputeReviewDaysAsync(ct);
        var now = DateTime.UtcNow;
        c.Assignment.Asset.UpdatedAt = RecordVersion.Next(c.Assignment.Asset.UpdatedAt);

        var dispute = new Dispute
        {
            RequestId = c.RequestId,
            AssetId = assetId,
            RaisedBy = user,
            Reason = reason,
            Status = "Open",
            CreatedAt = now
        };
        workflow.AddDispute(dispute);
        await repository.Save(ct);

        Audit(user, "CreateDispute", "Dispute", dispute.DisputeId);
        foreach (var verifierId in c.Request.LegalVerifications.Select(v => v.VerifierId).Distinct())
        {
            Notify(verifierId, "Dispute", "Có khiếu nại mới cần xem xét", $"Tài sản '{c.Assignment.Asset.AssetName}' có khiếu nại mới từ người thụ hưởng.");
        }
        await repository.Save(ct);

        var saved = await workflow.DisputeGraph(dispute.DisputeId, ct)
            ?? throw new WorkflowException(404, "Không tìm thấy khiếu nại.");
        return MapDispute(saved, reviewDays);
    }

    public async Task<IReadOnlyList<DisputeDto>> CaseDisputes(int user, int handoverId, CancellationToken ct)
    {
        var c = await BeneficiaryCase(user, handoverId, ct);
        var reviewDays = await DisputeReviewDaysAsync(ct);
        var disputes = await workflow.AssetDisputes(c.Assignment.AssetId, ct);
        return disputes.Select(d => MapDispute(d, reviewDays)).ToArray();
    }

    public async Task<IReadOnlyList<DisputeDto>> LegalDisputes(int user, string? status, CancellationToken ct)
    {
        await Require(user, ct, VaultService.VerifierRole);
        if (status is not null && status is not ("Open" or "Resolved" or "Rejected"))
            throw new WorkflowException(400, "Trạng thái khiếu nại dùng để lọc không hợp lệ.");

        var reviewDays = await DisputeReviewDaysAsync(ct);
        var disputes = await workflow.LegalDisputes(user, status, ct);
        return disputes.Select(d => MapDispute(d, reviewDays)).ToArray();
    }

    public async Task<DisputeDto> ResolveDispute(int user, int disputeId, ResolveDisputeInput input, CancellationToken ct)
    {
        await Require(user, ct, VaultService.VerifierRole);
        Validate(input);
        if (input.Status is not ("Resolved" or "Rejected"))
            throw new WorkflowException(400, "Trạng thái xử lý khiếu nại phải là Resolved hoặc Rejected.");
        var resolution = input.Resolution?.Trim() ?? "";
        if (string.IsNullOrEmpty(resolution) || resolution.Length > 2000)
            throw new WorkflowException(400, "Vui lòng nhập kết quả xử lý khiếu nại (tối đa 2000 ký tự).");

        var d = await workflow.DisputeGraph(disputeId, ct)
            ?? throw new WorkflowException(404, "Không tìm thấy khiếu nại.");

        if (!d.Request.LegalVerifications.Any(v => v.VerifierId == user))
            throw new WorkflowException(404, "Không tìm thấy khiếu nại thuộc hồ sơ thẩm định được phân công.");

        if (d.Request.ExecutorId == user || d.Request.Vault.OwnerId == user ||
            d.Request.HandoverCases.Any(c => c.Assignment.BeneficiaryId == user))
            throw new WorkflowException(403, "Người thẩm định có liên quan đến hồ sơ nên không được xử lý khiếu nại.");

        if (d.Status != "Open")
            throw new WorkflowException(409, "Khiếu nại này đã được xử lý trước đó.");

        var now = DateTime.UtcNow;
        d.Status = input.Status;
        d.Resolution = resolution;
        d.ResolvedBy = user;
        d.ResolvedAt = now;

        Audit(user, "ResolveDispute", "Dispute", disputeId);
        var resultLabel = d.Status == "Resolved" ? "được chấp nhận" : "bị bác bỏ";
        var notifyUsers = d.Asset.BeneficiaryAssignments
            .Where(b => b.Status == "Active")
            .Select(b => b.BeneficiaryId)
            .Append(d.RaisedBy)
            .Distinct();
        foreach (var targetUserId in notifyUsers)
        {
            Notify(targetUserId, "Dispute", "Khiếu nại đã được xử lý", $"Khiếu nại đối với tài sản '{d.Asset.AssetName}' đã {resultLabel}: {d.Resolution}");
        }

        await repository.Save(ct);
        var reviewDays = await DisputeReviewDaysAsync(ct);
        return MapDispute(d, reviewDays);
    }
}
