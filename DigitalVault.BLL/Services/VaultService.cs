using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Extensions;
using DigitalVault.BLL.Security;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;
using DigitalVault.DAL.Storage;
using Microsoft.Extensions.Configuration;
using System.ComponentModel.DataAnnotations;
using System.Drawing.Printing;
using System.Net;
using System.Net.Mail;
using VaultEntity = global::DigitalVault.DAL.Entities.DigitalVault;

namespace DigitalVault.BLL.Services;

public sealed class VaultService(
    IVaultRepository repository,
    IDocumentStore store,
    DocumentProtection protection,
    IOtpSender mailSender,
   IConfiguration configuration,
    IWorkflowRepository? workflow = null,
    SubscriptionQuotaService? quotas = null,
    ISystemSettingsService? settings = null,
    ISigningKeyRepository? signingKeys = null)
{
    public const string OwnerRole = "Owner";
    public const string ExecutorRole = "Executor";
    public const string BeneficiaryRole = "Beneficiary";
    public const string VerifierRole = "LegalVerifier";
    public const string AdminRole = "Admin";

    private async Task<User> Role(int userId, string role, CancellationToken ct)
    {
        var user = await repository.User(userId, ct);
        if (user is null || user.Status != "Active" || user.Authentications.Any(a => a.LockedUntil > DateTime.UtcNow) || !user.Roles.Any(x => x.RoleName == role))
            throw new WorkflowException(403, "Tài khoản không có vai trò cần thiết để thực hiện thao tác này.");
        return user;
    }

    private static AssetDto Map(DigitalAsset a) => new(a.AssetId, a.AssetName, a.AssetType, a.Description, a.Status,
        a.AssetDocuments.Where(d => d.Status == "Active").Select(d => new DocumentDto(d.DocumentId, d.FileName, d.FileType, d.IsEncrypted)).ToArray());

    private static VaultDto Map(VaultEntity v) => new(v.VaultId, v.VaultName, v.Description, v.Status);

    private static void ValidateInput(object input)
    {
        if (!Validator.TryValidateObject(input, new ValidationContext(input), new List<ValidationResult>(), true))
            throw new WorkflowException(400, "Thông tin gửi lên không hợp lệ.");
    }

    private static void Editable(VaultEntity vault)
    {
        if (vault.HandoverRequests.Any(r => r.Status != "Cancelled" && r.Status != "Declined")) throw new WorkflowException(409, "Kho đang có hồ sơ bàn giao nên không thể thay đổi.");
    }

    private async Task<User> OperatorRole(int user, CancellationToken ct)
    {
        var account = await repository.User(user, ct);
        if (account is null || account.Status != "Active" || account.Authentications.Any(a => a.LockedUntil > DateTime.UtcNow) || !account.Roles.Any(r => r.RoleName == ExecutorRole))
            throw new WorkflowException(403, "Cần tài khoản người thi hành đang hoạt động.");
        return account;
    }

    private async Task<VaultEntity> OwnedVault(int user, int vault, CancellationToken ct)
    {
        await Role(user, OwnerRole, ct);
        var v = await repository.Vault(vault, ct);
        if (v is null || v.OwnerId != user) throw new WorkflowException(404, "Không tìm thấy kho.");
        return v;
    }

    public async Task<PageDto<VaultDto>> OwnerVaults(int user, int page, int pageSize, CancellationToken ct)
    {
        await Role(user, OwnerRole, ct);
        ManagementService.Paging(page, pageSize);
        var allVaults = await repository.OwnerVaults(user, ct);
        var total = allVaults.Count;
        var items = allVaults.Skip((page - 1) * pageSize).Take(pageSize).Select(Map).ToArray();
        return new PageDto<VaultDto>(page, pageSize, items);
    }

    public async Task<VaultDto> OwnerVault(int user, int vault, CancellationToken ct) => Map(await OwnedVault(user, vault, ct));

    public async Task<VaultDto> CreateVault(int user, CreateVaultInput input, CancellationToken ct)
    {
        await Role(user, OwnerRole, ct);
        await HandoverEvidence.EnsureOwnerNotDeceased(user, workflow, store, protection, ct);
        ValidateInput(input);
        using var quotaLock = quotas is null ? null : await quotas.LockUser(user, ct);
        if (quotas is not null) await quotas.EnsureCanCreateVault(user, ct);
        var now = DateTime.UtcNow;
        var vault = new VaultEntity { OwnerId = user, VaultName = input.Name.Trim(), Description = input.Description?.Trim(), Status = "Active", CreatedAt = now, UpdatedAt = now };
        repository.Add(vault);
        repository.Add(new AuditLog { UserId = user, Action = "CreateVault", EntityType = "DigitalVault", EntityId = null, Result = "Success", Timestamp = now });
        await repository.Save(ct);
        return Map(vault);
    }

    public async Task<IReadOnlyList<AssetTypeOptionDto>> ActiveAssetTypes(CancellationToken ct)
    {
        var types = await repository.ActiveAssetTypes(ct);
        return types.Select(t => new AssetTypeOptionDto(t.Code, t.Name)).ToArray();
    }

    public async Task<AssetDto> CreateAsset(int user, CreateAssetInput input, CancellationToken ct)
    {
        ValidateInput(input);
        using var quotaLock = quotas is null ? null : await quotas.LockUser(user, ct);
        var vault = await OwnedVault(user, input.VaultId, ct);
        await HandoverEvidence.EnsureOwnerNotDeceased(user, workflow, store, protection, ct);
        if (vault.Status != "Active") throw new WorkflowException(409, "Kho không còn hoạt động.");
        Editable(vault);
        var assetType = await repository.AssetTypeByCode(input.Type.Trim(), ct);
        if (assetType is null || !assetType.IsActive)
            throw new WorkflowException(400, "Loại tài sản không hợp lệ hoặc đã ngừng hoạt động.");
        vault.UpdatedAt = RecordVersion.Next(vault.UpdatedAt);
        var now = DateTime.UtcNow;
        var asset = new DigitalAsset { VaultId = vault.VaultId, AssetName = input.Name.Trim(), AssetType = assetType.Code, Description = input.Description?.Trim(), Status = "Active", CreatedAt = now, UpdatedAt = now };
        asset.EncryptionKeys.Add(new EncryptionKey
        {
            EncryptedKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
            Algorithm = "AES-256-GCM",
            KeyVersion = 1,
            Status = "Active",
            CreatedAt = now
        });
        repository.Add(asset);
        Audit(user, "CreateAsset", "DigitalVault", vault.VaultId, "Success");
        await repository.Save(ct);
        return Map(asset);
    }

    private static HandoverDto Map(HandoverRequest r) => r.ToDto();

    private async Task<DigitalAsset> Owned(int user, int asset, CancellationToken ct)
    {
        await Role(user, OwnerRole, ct);
        var a = await repository.Asset(asset, ct);
        if (a is null || a.Vault.OwnerId != user) throw new WorkflowException(404, "Không tìm thấy tài sản.");
        return a;
    }

    private async Task<(HandoverRequest Request, User Account)> ExecutedWithUser(int user, int request, CancellationToken ct)
    {
        var account = await OperatorRole(user, ct);
        var r = await repository.Request(request, ct);
        if (r is null || r.ExecutorId != user || !r.Vault.ExecutorAssignments.Any(x => x.ExecutorId == user && (x.Status == "Active" || x.Status == "AutoAssigned" || r.Status == "Declined")))
            throw new WorkflowException(404, "Không tìm thấy hồ sơ hoặc phân công người thi hành đã hết hiệu lực.");
        if (r.Vault.OwnerId == user || r.HandoverCases.Any(c => c.Assignment.BeneficiaryId == user))
            throw new WorkflowException(403, "Người thi hành không được là chủ sở hữu hoặc người thụ hưởng.");
        return (r, account);
    }

    private async Task<HandoverRequest> Executed(int user, int request, CancellationToken ct) =>
        (await ExecutedWithUser(user, request, ct)).Request;

    public async Task<HandoverDto> CreateHandoverRequest(int user, int vaultId, string requestType, CancellationToken ct)
    {
        if (requestType != "Inheritance") throw new WorkflowException(400, "Chỉ hỗ trợ hồ sơ thừa kế.");
        return await new ManagementService(repository, workflow ?? throw new WorkflowException(503, "Hệ thống chưa cấu hình lưu trữ quy trình bàn giao."), store, protection, settings).CreateRequest(user, vaultId, ct);
    }

    public async Task<PageDto<AssetDto>> OwnerAssets(int user, int page, int pageSize, CancellationToken ct, int? vaultId = null)
    {
        await Role(user, OwnerRole, ct);
        ManagementService.Paging(page, pageSize);
        if (vaultId is <= 0) throw new WorkflowException(400, "Mã kho phải là số dương.");
        if (vaultId is not null) _ = await OwnedVault(user, vaultId.Value, ct);
        var allAssets = await repository.OwnerAssets(user, ct, vaultId);
        var items = allAssets.Skip((page - 1) * pageSize).Take(pageSize).Select(Map).ToArray();
        return new PageDto<AssetDto>(page, pageSize, items);
    }

    public async Task<AssetDto> OwnerAsset(int user, int asset, CancellationToken ct, int? vaultId = null)
    {
        if (vaultId is <= 0) throw new WorkflowException(400, "Mã kho phải là số dương.");
        if (vaultId is not null) _ = await OwnedVault(user, vaultId.Value, ct);
        var ownedAsset = await Owned(user, asset, ct);
        if (vaultId is not null && ownedAsset.VaultId != vaultId.Value) throw new WorkflowException(404, "Không tìm thấy tài sản trong kho đã chọn.");
        return Map(ownedAsset);
    }

    public async Task<PageDto<BeneficiaryDto>> Beneficiaries(int user, int? asset, int page, int pageSize, CancellationToken ct)
    {
        await Role(user, OwnerRole, ct);
        ManagementService.Paging(page, pageSize);
        var assets = asset.HasValue ? new List<DigitalAsset> { await Owned(user, asset.Value, ct) } : await repository.OwnerAssets(user, ct);
        var allItems = assets.SelectMany(a => a.BeneficiaryAssignments.Select(b => new BeneficiaryDto(a.AssetId, b.BeneficiaryId, b.Beneficiary.FullName, b.Allocation, b.Status, b.Relationship))).ToArray();
        var items = allItems.Skip((page - 1) * pageSize).Take(pageSize).ToArray();
        return new PageDto<BeneficiaryDto>(page, pageSize, items);
    }

    public async Task<BeneficiaryDto> AssignBeneficiary(int owner, int assetId, AssignBeneficiaryInput input, CancellationToken ct)
    {
        var asset = await Owned(owner, assetId, ct);
        await HandoverEvidence.EnsureOwnerNotDeceased(owner, workflow, store, protection, ct);
        ValidateInput(input);
        var relationship = RelationshipHelper.NormalizeOrThrow(input.Relationship);
        if (asset.Status != "Active" || asset.Vault.Status != "Active") throw new WorkflowException(409, "Kho hoặc tài sản không còn hoạt động.");
        Editable(asset.Vault); asset.Vault.UpdatedAt = RecordVersion.Next(asset.Vault.UpdatedAt);

        var recipient = await repository.UserByEmail(input.Email.Trim().ToLowerInvariant(), ct);
        if (recipient is null || recipient.Status != "Active")
        {
            // Tự động gửi email mời đăng ký tài khoản cho người thụ hưởng nếu chưa tồn tại hoặc chưa Active
            string appUrl = configuration["AppUrl"] ?? "https://digitalvault-zeta.vercel.app";
            string registerUrl = $"{appUrl}/register?email={Uri.EscapeDataString(input.Email.Trim())}";
            await SendInvitationEmailAsync(input.Email.Trim(), registerUrl, ct);

            throw new WorkflowException(404, "Không tìm thấy tài khoản người nhận. Hệ thống đã gửi email mời đăng ký đến người này.");
        }

        if (recipient.UserId == owner) throw new WorkflowException(400, "Bạn không thể chỉ định chính mình làm người thụ hưởng.");
        if (await HandoverEvidence.IsUserDeceased(recipient.UserId, workflow, store, protection, ct))
            throw new WorkflowException(409, "Tài khoản người nhận đã có hồ sơ báo tử kèm giấy chứng tử, không thể chỉ định làm người thụ hưởng.");
        if (asset.BeneficiaryAssignments.Any(x => x.BeneficiaryId == recipient.UserId && (x.Status == "Active" || x.Status == "Pending")))
            throw new WorkflowException(409, "Người này đã được gán cho tài sản.");
        var now = DateTime.UtcNow;
        if (!recipient.Roles.Any(x => x.RoleName == BeneficiaryRole))
        {
            var role = await repository.Role(BeneficiaryRole, ct);
            if (role is null) { role = new Role { RoleName = BeneficiaryRole }; repository.Add(role); }
            recipient.Roles.Add(role);
            recipient.UpdatedAt = RecordVersion.Next(recipient.UpdatedAt);
        }
        var assignment = new BeneficiaryAssignment
        {
            AssetId = assetId,
            BeneficiaryId = recipient.UserId,
            Allocation = 100m,
            Relationship = relationship,
            Status = "Active",
            CreatedAt = now,
            UpdatedAt = now
        };
        repository.Add(assignment);
        asset.UpdatedAt = RecordVersion.Next(asset.UpdatedAt);
        Audit(owner, "AssignBeneficiary", "DigitalAsset", assetId, "Success");
        repository.Add(new Notification { UserId = recipient.UserId, Type = "Allocation", Title = "Bạn đã được chỉ định làm người thụ hưởng", Message = "Một chủ sở hữu kho di sản đã chỉ định bạn làm người thụ hưởng tài sản số. Quyền truy cập sẽ được mở sau khi hồ sơ bàn giao được duyệt pháp lý và xác thực danh tính.", CreatedAt = now });
        try
        {
            await repository.Save(ct);
        }
        catch (RepositoryDuplicateException) { throw new WorkflowException(409, "Danh sách người thụ hưởng vừa thay đổi. Hãy tải lại rồi thử lại."); }
        return new BeneficiaryDto(assetId, recipient.UserId, recipient.FullName, assignment.Allocation, assignment.Status, assignment.Relationship);
    }

    private async Task SendInvitationEmailAsync(string toEmail, string registerUrl, CancellationToken ct)
    {
        var subject = "Lời mời đăng ký tài khoản người thụ hưởng - AeternaVault";
        var body = $"Xin chào,\n\n" +
                   $"Bạn đã được chỉ định làm người thụ hưởng cho một tài sản số trên hệ thống AeternaVault (DigitalVault).\n\n" +
                   $"Để tiếp nhận quyền thụ hưởng tài sản này, vui lòng truy cập theo đường link bên dưới để đăng ký tài khoản:\n\n" +
                   $"{registerUrl}\n\n" +
                   $"Trân trọng,\n" +
                   $"Đội ngũ AeternaVault";

        try
        {
            await mailSender.SendEmail(toEmail, subject, body, ct);
        }
        catch
        {
            // Không làm gián đoạn luồng chính nếu dịch vụ gửi mail bị gián đoạn
        }
    }

    private Task<int> MaxFileSizeMb(CancellationToken ct)
        => settings?.GetIntAsync(SystemSettingKeys.UploadMaxFileSizeMb, 10, ct) ?? Task.FromResult(10);

    private static void Validate(UploadFile file, int maxMb)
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

    private async Task<string?> RequireSignatureAsync(UploadFile file, byte[]? signature, int signer, CancellationToken ct)
    {
        var signerPublicKey = signingKeys is null
            ? null
            : (await signingKeys.GetActiveByUserIdAsync(signer, ct))?.PublicKeyPem;

        if (!protection.Accepts(file.Content, signature, signer, signerPublicKey))
            throw new WorkflowException(400, "Bạn chưa tạo khóa ký hoặc chữ ký không khớp.");

        return signature is { Length: > 0 } ? signerPublicKey : null;
    }

    public async Task<DocumentDto> UploadOwnerDocument(int user, int assetId, int? beneficiaryId,
        UploadFile file, byte[]? signature, CancellationToken ct)
    {
        var asset = await Owned(user, assetId, ct);
        await HandoverEvidence.EnsureOwnerNotDeceased(user, workflow, store, protection, ct);
        using var quotaLock = quotas is null ? null : await quotas.LockUser(user, ct);
        if (asset.Vault.Status != "Active" || asset.Status != "Active") throw new WorkflowException(409, "Kho hoặc tài sản không còn hoạt động.");
        Editable(asset.Vault);
        if (beneficiaryId is not null)
        {
            if (beneficiaryId == user) throw new WorkflowException(400, "Chủ sở hữu không thể thừa kế tài sản của chính mình.");
            await Role(beneficiaryId.Value, BeneficiaryRole, ct);
            if (!asset.BeneficiaryAssignments.Any(a => a.BeneficiaryId == beneficiaryId && a.Status == "Active"))
                throw new WorkflowException(409, "Hãy chọn người thụ hưởng đã được phân bổ; tải giấy tờ không tạo phân bổ mới.");
        }
        Validate(file, await MaxFileSizeMb(ct));
        var signerPublicKey = await RequireSignatureAsync(file, signature, user, ct);
        var protectedBytes = protection.Encrypt(new ProtectedDocument(file, user, signature, SignerPublicKey: signerPublicKey));
        if (quotas is not null) await quotas.EnsureStorageAvailable(user, protectedBytes.LongLength, ct);
        var path = await store.Write(protectedBytes, ct);
        try
        {
            var doc = new AssetDocument
            {
                AssetId = assetId,
                FileName = file.FileName,
                FileType = file.FileType,
                StoragePath = path,
                IsEncrypted = true,
                UploadedBy = user,
                Status = "Active",
                UploadedAt = DateTime.UtcNow
            };
            repository.Add(doc);
            asset.UpdatedAt = RecordVersion.Next(asset.UpdatedAt); asset.Vault.UpdatedAt = RecordVersion.Next(asset.Vault.UpdatedAt);
            Audit(user, "UploadAssetDocument", "DigitalAsset", assetId, "Alive_Signed");
            await repository.Save(ct); // Truyền true cho IsEncrypted và true cho SignatureValid
            return new(doc.DocumentId, doc.FileName, doc.FileType, true, signature is null ? null : true);
        }
        catch { await store.Delete(path); throw; }
    }

    public async Task<PageDto<HandoverDto>> Requests(int user, int page, int pageSize, CancellationToken ct)
    {
        await OperatorRole(user, ct);
        ManagementService.Paging(page, pageSize);
        var allRequests = (await repository.Requests(user, ct))
            .Where(r => r.Vault.ExecutorAssignments.Any(x => x.ExecutorId == user && (x.Status == "Active" || x.Status == "AutoAssigned" || r.Status == "Declined")))
            .Select(Map)
            .ToArray();
        var items = allRequests.Skip((page - 1) * pageSize).Take(pageSize).ToArray();
        return new PageDto<HandoverDto>(page, pageSize, items);
    }

    public async Task<HandoverDto> Request(int user, int request, CancellationToken ct)
    {
        var r = await Executed(user, request, ct);
        var documents = new List<DocumentDto>();
        var verifications = r.LegalVerifications.OrderBy(v => v.SubmittedAt).ToList();
        foreach (var d in r.HandoverDocuments)
        {
            int? verificationId = verifications.Count > 0
                ? (verifications.FirstOrDefault(v => v.SubmittedAt >= d.CreatedAt.AddSeconds(-10)) ?? verifications.Last()).VerificationId
                : null;
            try
            {
                var content = await Read(d.StoragePath, ct);
                documents.Add(new DocumentDto(d.HandoverDocumentId, d.FileName, d.FileType, d.IsEncrypted, content.SignatureValid, content.Purpose, d.CreatedAt, verificationId));
            }
            catch (WorkflowException ex) when (ex.StatusCode == 503)
            {
                documents.Add(new DocumentDto(d.HandoverDocumentId, d.FileName, d.FileType, d.IsEncrypted, false, null, d.CreatedAt, verificationId));
            }
        }
        return Map(r) with { Documents = documents };
    }

    private async Task<(User Account, HandoverDocument Document, DocumentContent Content)> ReadRequestDocumentAsync(int user, int request, int document, CancellationToken ct)
    {
        var (r, account) = await ExecutedWithUser(user, request, ct);
        var d = r.HandoverDocuments.SingleOrDefault(x => x.HandoverDocumentId == document) ?? throw new WorkflowException(404, "Không tìm thấy giấy tờ.");
        var content = await Read(d.StoragePath, ct);
        return (account, d, content);
    }

    public async Task<DocumentContent> RequestDocument(int user, int request, int document, CancellationToken ct)
    {
        var (_, d, content) = await ReadRequestDocumentAsync(user, request, document, ct);
        Audit(user, "DownloadDocument", "HandoverDocument", d.HandoverDocumentId, "Success");
        await repository.Save(ct);
        return content;
    }

    public async Task<DocumentDeliveryDto> DeliverRequestDocument(int user, int request, int document, CancellationToken ct)
    {
        var (account, d, content) = await ReadRequestDocumentAsync(user, request, document, ct);
        var delivery = await DeliverDocumentByEmailAsync(mailSender, account.Email, content, ct);
        Audit(user, "DownloadDocument", "HandoverDocument", d.HandoverDocumentId, "Success");
        await repository.Save(ct);
        return delivery;
    }

    private async Task<DocumentContent> Read(string path, CancellationToken ct)
    {
        var doc = await protection.Read(store, path, ct);
        bool? sigValid = (doc.Signature is null || doc.Signature.Length == 0)
            ? null
            : protection.Verify(doc.File.Content, doc.Signature, doc.SignerId, doc.SignerPublicKey);
        return new DocumentContent(doc.File.FileName, doc.File.FileType, doc.File.Content, sigValid, doc.Purpose);
    }

    public Task<DocumentDto> UploadDeathCertificate(int user, int request, UploadFile file, byte[]? signature, CancellationToken ct) =>
        UploadHandoverDocument(user, request, file, signature, ct, "DeathCertificate");

    public async Task<DocumentDto> UploadHandoverDocument(int user, int request, UploadFile file, byte[]? signature, CancellationToken ct, string purpose = "Evidence")
    {
        var r = await Executed(user, request, ct);
        if (r.Status is not ("Draft" or "Rejected" or "Additional_Info")) throw new WorkflowException(409, "Chỉ sửa được giấy tờ trước khi nộp thẩm định.");
        if (purpose is not ("DeathCertificate" or "Evidence")) throw new WorkflowException(400, "Loại giấy tờ bàn giao không hợp lệ.");
        Validate(file, await MaxFileSizeMb(ct));
        var signerPublicKey = signature is not null ? await RequireSignatureAsync(file, signature, user, ct) : null;
        using var quotaLock = quotas is null ? null : await quotas.LockUser(r.Vault.OwnerId, ct);
        var protectedBytes = protection.Encrypt(new ProtectedDocument(file, user, signature, purpose, SignerPublicKey: signerPublicKey));
        if (quotas is not null) await quotas.EnsureStorageAvailable(r.Vault.OwnerId, protectedBytes.LongLength, ct);
        var path = await store.Write(protectedBytes, ct);
        try
        {
            var d = new HandoverDocument { RequestId = request, FileName = file.FileName, FileType = file.FileType, StoragePath = path, IsEncrypted = true, UploadedBy = user, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            repository.Add(d); r.Vault.UpdatedAt = RecordVersion.Next(r.Vault.UpdatedAt); Audit(user, purpose == "DeathCertificate" ? "UploadDeathCertificate" : "UploadHandoverDocument", "HandoverRequest", request, "Success");
            if (purpose == "DeathCertificate") Audit(user, "ReportOwnerDeceased", "User", r.Vault.OwnerId, "ReportedDeceased");
            await repository.Save(ct); return new(d.HandoverDocumentId, d.FileName, d.FileType, true);
        }
        catch { await store.Delete(path); throw; }
    }

    public async Task StartHandover(int user, int request, CancellationToken ct)
    {
        var r = await Executed(user, request, ct);
        if (r.Status != "Approved" || !r.LegalVerifications.Any(v => v.Status == "Approved")) throw new WorkflowException(409, "Hồ sơ cần được thẩm định pháp lý chấp thuận trước.");
        r.Status = "In_Progress"; r.Vault.UpdatedAt = RecordVersion.Next(r.Vault.UpdatedAt);
        Audit(user, "StartHandover", "HandoverRequest", request, "Success"); await repository.Save(ct);
    }

    public async Task Complete(int user, int request, UploadFile file, byte[]? signature, CancellationToken ct)
    {
        var r = await Executed(user, request, ct);
        if (r.Status != "Approved" && r.Status != "In_Progress") throw new WorkflowException(409, "Hồ sơ phải đã được duyệt hoặc đang thực hiện.");
        if (!r.LegalVerifications.Any(x => x.Status == "Approved") || r.HandoverCases.Count == 0)
            throw new WorkflowException(409, "Hồ sơ cần được thẩm định chấp thuận và có phần bàn giao.");
        Validate(file, await MaxFileSizeMb(ct));
        var signerPublicKey = await RequireSignatureAsync(file, signature, user, ct);
        using var quotaLock = quotas is null ? null : await quotas.LockUser(r.Vault.OwnerId, ct);
        var protectedBytes = protection.Encrypt(new ProtectedDocument(file, user, signature, SignerPublicKey: signerPublicKey));
        if (quotas is not null) await quotas.EnsureStorageAvailable(r.Vault.OwnerId, protectedBytes.LongLength, ct);
        var path = await store.Write(protectedBytes, ct);
        try
        {
            repository.Add(new HandoverDocument
            {
                RequestId = request,
                FileName = Path.GetFileName(file.FileName),
                FileType = file.FileType,
                StoragePath = path,
                IsEncrypted = true,
                UploadedBy = user,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
            r.Status = "Completed"; r.CompletedAt = DateTime.UtcNow; r.Vault.UpdatedAt = RecordVersion.Next(r.Vault.UpdatedAt);
            foreach (var c in r.HandoverCases) { c.Status = "Completed"; c.CompletedAt = DateTime.UtcNow; }
            foreach (var recipient in r.HandoverCases.Select(c => c.Assignment.BeneficiaryId).Distinct())
                repository.Add(new Notification { UserId = recipient, Type = "Handover", Title = "Bàn giao di sản đã hoàn tất", Message = "Người thi hành đã hoàn tất bàn giao di sản của bạn. Vui lòng kiểm tra tài sản thừa kế và xác nhận đã nhận.", CreatedAt = DateTime.UtcNow });
            Audit(user, "CompleteHandover", "HandoverRequest", request, "Success");
            await repository.Save(ct);
        }
        catch { await store.Delete(path); throw; }
    }

    public Task<int> RequestLegal(int user, int request, int verifier, string? comment, UploadFile file, CancellationToken ct) =>
        RequestLegal(user, request, verifier, comment, file, null, ct);

    public async Task<int> RequestLegal(int user, int request, int verifier, string? comment, UploadFile file, byte[]? signature, CancellationToken ct)
    {
        var r = await Executed(user, request, ct);
        if (r.Status is not ("Draft" or "Rejected" or "Additional_Info")) throw new WorkflowException(409, "Chỉ nộp được hồ sơ nháp, bị từ chối hoặc cần bổ sung.");
        await Role(verifier, VerifierRole, ct);
        if (verifier == user || verifier == r.Vault.OwnerId || r.HandoverCases.Any(c => c.Assignment.BeneficiaryId == verifier) ||
            await HandoverEvidence.IsUserDeceased(verifier, workflow, store, protection, ct))
            throw new WorkflowException(400, "Cần người thẩm định pháp lý không liên quan đến hồ sơ.");
        if (comment?.Length > 2000) throw new WorkflowException(400, "Ghi chú tối đa 2000 ký tự.");
        await HandoverEvidence.RequireDeathCertificate(r, store, protection, ct);
        Validate(file, await MaxFileSizeMb(ct));
        var signerPublicKey = signature is not null ? await RequireSignatureAsync(file, signature, user, ct) : null;
        using var quotaLock = quotas is null ? null : await quotas.LockUser(r.Vault.OwnerId, ct);
        var protectedBytes = protection.Encrypt(new ProtectedDocument(file, user, signature, "Evidence", SignerPublicKey: signerPublicKey));
        if (quotas is not null) await quotas.EnsureStorageAvailable(r.Vault.OwnerId, protectedBytes.LongLength, ct);
        var path = await store.Write(protectedBytes, ct);
        try
        {
            var verification = new LegalVerification { RequestId = request, VerifierId = verifier, Comment = comment, Status = "Pending", SubmittedAt = DateTime.UtcNow };
            repository.Add(verification);
            repository.Add(new HandoverDocument
            {
                RequestId = request,
                FileName = Path.GetFileName(file.FileName),
                FileType = file.FileType,
                StoragePath = path,
                IsEncrypted = true,
                UploadedBy = user,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
            r.Status = "Pending_Legal"; r.SubmittedAt = DateTime.UtcNow; r.Vault.UpdatedAt = RecordVersion.Next(r.Vault.UpdatedAt);
            Audit(user, "RequestLegalVerification", "HandoverRequest", request, "Success");
            repository.Add(new Notification { UserId = verifier, Type = "LegalReview", Title = "Có hồ sơ mới cần thẩm định pháp lý", Message = $"Hồ sơ #{request} đã được gửi đến bạn để thẩm định pháp lý độc lập.", CreatedAt = DateTime.UtcNow });
            await repository.Save(ct);
            return verification.VerificationId;
        }
        catch { await store.Delete(path); throw; }
    }

    public async Task<PageDto<InheritanceDto>> Inherited(int user, int page, int pageSize, CancellationToken ct)
    {
        await Role(user, BeneficiaryRole, ct);
        ManagementService.Paging(page, pageSize);
        var allItems = (await repository.Inherited(user, ct)).Select(x => new InheritanceDto(x.HandoverId, x.Assignment.Allocation, Map(x.Assignment.Asset))).ToArray();
        var items = allItems.Skip((page - 1) * pageSize).Take(pageSize).ToArray();
        return new PageDto<InheritanceDto>(page, pageSize, items);
    }

    public async Task<InheritanceDto> InheritedAsset(int user, int asset, CancellationToken ct)
    {
        var result = await Inherited(user, 1, 100, ct);
        return result.Items.FirstOrDefault(x => x.Asset.AssetId == asset) ?? throw new WorkflowException(404, "Không tìm thấy tài sản thừa kế.");
    }

    private async Task<(User Account, AssetDocument Document, DocumentContent Content)> ReadInheritedDocumentAsync(int user, int asset, int document, CancellationToken ct)
    {
        await InheritedAsset(user, asset, ct);
        var account = await Role(user, BeneficiaryRole, ct);
        var a = await repository.Asset(asset, ct) ?? throw new WorkflowException(404, "Không tìm thấy tài sản.");
        var d = a.AssetDocuments.SingleOrDefault(x => x.DocumentId == document && x.Status == "Active") ?? throw new WorkflowException(404, "Không tìm thấy giấy tờ đã bàn giao.");
        if (workflow is not null && await workflow.HasOpenDisputeForAsset(asset, ct))
            throw new WorkflowException(409, "Tài sản đang có khiếu nại chưa được giải quyết, tạm thời không thể tải tài liệu.");
        var content = await Read(d.StoragePath, ct);
        return (account, d, content);
    }

    public async Task<DocumentContent> InheritedDocument(int user, int asset, int document, CancellationToken ct)
    {
        var (_, d, content) = await ReadInheritedDocumentAsync(user, asset, document, ct);
        Audit(user, "DownloadDocument", "AssetDocument", d.DocumentId, "Success");
        await repository.Save(ct);
        return content;
    }

    public async Task<DocumentDeliveryDto> DeliverInheritedDocument(int user, int asset, int document, CancellationToken ct)
    {
        var (account, d, content) = await ReadInheritedDocumentAsync(user, asset, document, ct);
        var delivery = await DeliverDocumentByEmailAsync(mailSender, account.Email, content, ct);
        Audit(user, "DownloadDocument", "AssetDocument", d.DocumentId, "Success");
        await repository.Save(ct);
        return delivery;
    }

    internal static async Task<DocumentDeliveryDto> DeliverDocumentByEmailAsync(
        IOtpSender? sender,
        string? recipientEmail,
        DocumentContent doc,
        CancellationToken ct)
    {
        if (sender is null)
            throw new WorkflowException(503, "Dịch vụ gửi email chưa được cấu hình.");

        var trimmedEmail = recipientEmail?.Trim();
        if (string.IsNullOrWhiteSpace(trimmedEmail)
            || !MailAddress.TryCreate(trimmedEmail, out var parsed)
            || !string.Equals(parsed.Address, trimmedEmail, StringComparison.OrdinalIgnoreCase))
        {
            throw new WorkflowException(400, "Tài khoản chưa có địa chỉ email hợp lệ để nhận giấy tờ.");
        }

        var safeFileName = PasswordZipArchive.SanitizeEntryFileName(doc.FileName);
        var zipFileName = PasswordZipArchive.BuildZipFileName(safeFileName);
        var password = PasswordZipArchive.GeneratePassword();
        var zipBytes = PasswordZipArchive.Create(safeFileName, doc.Content, password);

        var subject = $"DigitalVault - Giấy tờ được bảo vệ: {safeFileName}";
        var signatureNote = doc.SignatureValid switch
        {
            true => "Trạng thái chữ ký số: Hợp lệ (đã xác minh).\n",
            false => "Trạng thái chữ ký số: KHÔNG hợp lệ hoặc không thể xác minh.\n",
            null => string.Empty
        };
        var body =
            $"Xin chào,\n\n" +
            $"Hệ thống DigitalVault đã nén giấy tờ bạn yêu cầu tải xuống thành tệp .zip có mật khẩu bảo vệ.\n\n" +
            $"Tên giấy tờ gốc: {safeFileName}\n" +
            $"Tệp đính kèm: {zipFileName}\n" +
            $"Mật khẩu giải nén: {password}\n" +
            signatureNote +
            $"\nLưu ý bảo mật: Tuyệt đối không chia sẻ mật khẩu giải nén hoặc email này cho bất kỳ ai khác.";

        await sender.SendEmailWithAttachment(
            trimmedEmail,
            subject,
            body,
            new EmailAttachment(zipFileName, "application/zip", zipBytes),
            ct);

        return new DocumentDeliveryDto(
            "Giấy tờ đã được nén thành tệp .zip có mật khẩu bảo vệ và gửi tới email của bạn.",
            safeFileName,
            zipFileName,
            MaskEmail(trimmedEmail),
            doc.SignatureValid);
    }

    private static string MaskEmail(string email)
    {
        var atIndex = email.LastIndexOf('@');
        if (atIndex <= 0)
            return "***";

        var local = email[..atIndex];
        var domain = email[atIndex..];
        return $"{local[0]}***{domain}";
    }

    private void Audit(int user, string action, string type, int id, string result) => repository.Add(new AuditLog
    { UserId = user, Action = action, EntityType = type, EntityId = id, Result = result, Timestamp = DateTime.UtcNow });

    public async Task AcceptBeneficiary(int beneficiaryUserId, int assetId, CancellationToken ct)
    {
        await Role(beneficiaryUserId, BeneficiaryRole, ct);
        var asset = await repository.Asset(assetId, ct) ?? throw new WorkflowException(404, "Không tìm thấy tài sản.");

        var assignment = asset.BeneficiaryAssignments.FirstOrDefault(x => x.BeneficiaryId == beneficiaryUserId && x.Status == "Pending")
            ?? throw new WorkflowException(404, "Không tìm thấy phân bổ đang chờ.");

        assignment.Status = "Active";
        assignment.UpdatedAt = DateTime.UtcNow;
        asset.UpdatedAt = RecordVersion.Next(asset.UpdatedAt);

        Audit(beneficiaryUserId, "AcceptBeneficiaryAssignment", "DigitalAsset", assetId, "Success");
        await repository.Save(ct);
    }

    public async Task RejectBeneficiary(int beneficiaryUserId, int assetId, CancellationToken ct)
    {
        await Role(beneficiaryUserId, BeneficiaryRole, ct);
        var asset = await repository.Asset(assetId, ct) ?? throw new WorkflowException(404, "Không tìm thấy tài sản.");

        var assignment = asset.BeneficiaryAssignments.FirstOrDefault(x => x.BeneficiaryId == beneficiaryUserId && x.Status == "Pending")
            ?? throw new WorkflowException(404, "Không tìm thấy phân bổ đang chờ.");

        assignment.Status = "Rejected";
        assignment.UpdatedAt = DateTime.UtcNow;
        asset.UpdatedAt = RecordVersion.Next(asset.UpdatedAt);

        Audit(beneficiaryUserId, "RejectBeneficiaryAssignment", "DigitalAsset", assetId, "Success");
        await repository.Save(ct);
    }
}