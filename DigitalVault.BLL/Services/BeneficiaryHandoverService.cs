using System.Security.Cryptography;
using System.Text;
using DigitalVault.BLL.Common;
using DigitalVault.BLL.DTOs.Beneficiary;
using DigitalVault.BLL.DTOs.Common;
using DigitalVault.BLL.Exceptions;
using DigitalVault.BLL.Interfaces;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;
using Microsoft.Extensions.Caching.Memory;

namespace DigitalVault.BLL.Services;

public class BeneficiaryHandoverService : IBeneficiaryHandoverService
{
    private static readonly TimeSpan OtpChallengeTtl = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan OtpVerifiedTtl = TimeSpan.FromMinutes(30);
    private const int MaxOtpAttempts = 5;

    private readonly IBeneficiaryHandoverRepository _beneficiaryRepository;
    private readonly IFileStorageService _fileStorageService;
    private readonly DigitalVault.BLL.Interfaces.IFileStorageService _ownerFileStorageService;
    private readonly IEncryptionService _ownerEncryptionService;
    private readonly IAssetDocumentRepository _assetDocumentRepository;
    private readonly IEmailService _emailService;
    private readonly INotificationService _notificationService;
    private readonly IAuditLogService _auditLogService;
    private readonly ICurrentUserService _currentUserService;
    private readonly IMemoryCache _memoryCache;

    public BeneficiaryHandoverService(
        IBeneficiaryHandoverRepository beneficiaryRepository,
        IFileStorageService fileStorageService,
        DigitalVault.BLL.Interfaces.IFileStorageService ownerFileStorageService,
        IEncryptionService ownerEncryptionService,
        IAssetDocumentRepository assetDocumentRepository,
        IEmailService emailService,
        INotificationService notificationService,
        IAuditLogService auditLogService,
        ICurrentUserService currentUserService,
        IMemoryCache memoryCache)
    {
        _beneficiaryRepository = beneficiaryRepository;
        _fileStorageService = fileStorageService;
        _ownerFileStorageService = ownerFileStorageService;
        _ownerEncryptionService = ownerEncryptionService;
        _assetDocumentRepository = assetDocumentRepository;
        _emailService = emailService;
        _notificationService = notificationService;
        _auditLogService = auditLogService;
        _currentUserService = currentUserService;
        _memoryCache = memoryCache;
    }

    public async Task<List<BeneficiaryCaseSummaryDto>> GetMyCasesAsync(CancellationToken cancellationToken = default)
    {
        var beneficiaryId = _currentUserService.RequireRole(RoleNames.Beneficiary);
        var cases = await _beneficiaryRepository.GetCasesByBeneficiaryIdAsync(beneficiaryId, cancellationToken);

        return cases.Select(c => new BeneficiaryCaseSummaryDto
        {
            HandoverId = c.HandoverId,
            RequestId = c.RequestId,
            VaultName = c.Request.Vault.VaultName,
            OwnerName = c.Request.Vault.Owner.FullName,
            AssetId = c.Assignment.AssetId,
            AssetName = c.Assignment.Asset.AssetName,
            AssetType = c.Assignment.Asset.AssetType,
            Allocation = c.Assignment.Allocation,
            Status = c.Status,
            IsOtpVerified = IsOtpVerified(beneficiaryId, c.HandoverId),
            IsReceiptConfirmed = c.BeneficiaryReceipts.Any(r => r.BeneficiaryId == beneficiaryId),
            CompletedAt = c.CompletedAt
        }).ToList();
    }

    public async Task<OtpRequestResponseDto> RequestOtpAsync(int handoverId, CancellationToken cancellationToken = default)
    {
        var beneficiaryId = _currentUserService.RequireRole(RoleNames.Beneficiary);
        var handoverCase = await RequireOwnedCaseAsync(handoverId, beneficiaryId, "Beneficiary_Otp_Request", cancellationToken);

        EnsureApprovedRequest(handoverCase);

        var otpCode = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        var expiresAtUtc = DateTime.UtcNow.Add(OtpChallengeTtl);
        var challenge = new OtpChallengeEntry(HashOtp(otpCode), expiresAtUtc, 0);

        _memoryCache.Set(GetChallengeCacheKey(beneficiaryId, handoverId), challenge, expiresAtUtc);

        await _emailService.SendOtpEmailAsync(
            handoverCase.Assignment.Beneficiary.Email,
            handoverCase.Assignment.Beneficiary.FullName,
            otpCode,
            handoverId,
            cancellationToken);

        await _auditLogService.RecordAsync(
            beneficiaryId,
            "Beneficiary_Otp_Request",
            "HandoverCase",
            handoverId,
            AuditResults.Success,
            cancellationToken);

        return new OtpRequestResponseDto
        {
            HandoverId = handoverId,
            Message = "OTP verification code has been sent to your registered email.",
            ExpiresAtUtc = expiresAtUtc
        };
    }

    public async Task<OtpVerifyResponseDto> VerifyOtpAsync(
        int handoverId,
        OtpVerifyRequestDto dto,
        CancellationToken cancellationToken = default)
    {
        var beneficiaryId = _currentUserService.RequireRole(RoleNames.Beneficiary);
        var handoverCase = await RequireOwnedCaseAsync(handoverId, beneficiaryId, "Beneficiary_Otp_Verify", cancellationToken);

        EnsureApprovedRequest(handoverCase);

        var challengeKey = GetChallengeCacheKey(beneficiaryId, handoverId);
        if (!_memoryCache.TryGetValue<OtpChallengeEntry>(challengeKey, out var challenge) || challenge is null)
        {
            await _auditLogService.RecordAsync(
                beneficiaryId,
                "Beneficiary_Otp_Verify",
                "HandoverCase",
                handoverId,
                AuditResults.Failed,
                cancellationToken);
            throw new BadRequestException("OTP code has expired or has not been requested.");
        }

        if (challenge.FailedAttempts >= MaxOtpAttempts)
        {
            await _auditLogService.RecordAsync(
                beneficiaryId,
                "Beneficiary_Otp_Verify",
                "HandoverCase",
                handoverId,
                AuditResults.Failed,
                cancellationToken);
            throw new BadRequestException("Maximum OTP verification attempts exceeded. Please request a new OTP.");
        }

        var candidateHash = HashOtp(dto.OtpCode.Trim());
        if (!CryptographicOperations.FixedTimeEquals(candidateHash, challenge.OtpHash))
        {
            var updated = challenge with { FailedAttempts = challenge.FailedAttempts + 1 };
            _memoryCache.Set(challengeKey, updated, challenge.ExpiresAtUtc);

            await _auditLogService.RecordAsync(
                beneficiaryId,
                "Beneficiary_Otp_Verify",
                "HandoverCase",
                handoverId,
                AuditResults.Failed,
                cancellationToken);
            throw new BadRequestException("Invalid OTP code.");
        }

        _memoryCache.Remove(challengeKey);
        var unlockedUntilUtc = DateTime.UtcNow.Add(OtpVerifiedTtl);
        _memoryCache.Set(GetVerifiedCacheKey(beneficiaryId, handoverId), true, unlockedUntilUtc);

        await _auditLogService.RecordAsync(
            beneficiaryId,
            "Beneficiary_Otp_Verify",
            "HandoverCase",
            handoverId,
            AuditResults.Success,
            cancellationToken);

        return new OtpVerifyResponseDto
        {
            HandoverId = handoverId,
            Verified = true,
            UnlockedUntilUtc = unlockedUntilUtc
        };
    }

    public async Task<BeneficiaryInheritanceDto> GetInheritanceAsync(int handoverId, CancellationToken cancellationToken = default)
    {
        var beneficiaryId = _currentUserService.RequireRole(RoleNames.Beneficiary);
        var handoverCase = await RequireOwnedCaseAsync(handoverId, beneficiaryId, "Beneficiary_View_Inheritance", cancellationToken);
        await EnsureOtpVerifiedAsync(beneficiaryId, handoverId, "Beneficiary_View_Inheritance", cancellationToken);

        await _auditLogService.RecordAsync(
            beneficiaryId,
            "Beneficiary_View_Inheritance",
            "HandoverCase",
            handoverId,
            AuditResults.Success,
            cancellationToken);

        var asset = handoverCase.Assignment.Asset;
        return new BeneficiaryInheritanceDto
        {
            HandoverId = handoverCase.HandoverId,
            RequestId = handoverCase.RequestId,
            VaultName = handoverCase.Request.Vault.VaultName,
            OwnerName = handoverCase.Request.Vault.Owner.FullName,
            AssetId = asset.AssetId,
            AssetName = asset.AssetName,
            AssetType = asset.AssetType,
            Description = asset.Description,
            Allocation = handoverCase.Assignment.Allocation,
            Status = handoverCase.Status,
            IsReceiptConfirmed = handoverCase.BeneficiaryReceipts.Any(r => r.BeneficiaryId == beneficiaryId),
            Documents = asset.AssetDocuments
                .Where(d => d.Status == "Active")
                .OrderByDescending(d => d.UploadedAt)
                .Select(d => new AssetDocumentDto
                {
                    DocumentId = d.DocumentId,
                    AssetId = d.AssetId,
                    FileName = d.FileName,
                    FileType = d.FileType,
                    FileHash = d.FileHash,
                    IsEncrypted = d.IsEncrypted,
                    Status = d.Status,
                    UploadedAt = d.UploadedAt
                })
                .ToList()
        };
    }

    public async Task<FileDownloadDto> DownloadAssetDocumentAsync(
        int handoverId,
        int documentId,
        CancellationToken cancellationToken = default)
    {
        var beneficiaryId = _currentUserService.RequireRole(RoleNames.Beneficiary);
        await RequireOwnedCaseAsync(handoverId, beneficiaryId, "Beneficiary_Document_Download", cancellationToken);
        await EnsureOtpVerifiedAsync(beneficiaryId, handoverId, "Beneficiary_Document_Download", cancellationToken);

        var doc = await _beneficiaryRepository.GetAssetDocumentForCaseAsync(handoverId, documentId, cancellationToken)
            ?? throw new NotFoundException($"Asset document {documentId} not found for handover case {handoverId}.");

        var contentBytes = await ReadDecryptedDocumentBytesAsync(doc, cancellationToken);
        var computedHash = ComputeSha256Hex(contentBytes);

        if (!string.IsNullOrWhiteSpace(doc.FileHash)
            && !string.Equals(doc.FileHash, computedHash, StringComparison.OrdinalIgnoreCase))
        {
            await _auditLogService.RecordAsync(
                beneficiaryId,
                "Beneficiary_Document_Download",
                "AssetDocument",
                doc.DocumentId,
                AuditResults.Failed,
                cancellationToken);
            throw new ConflictException("Tài liệu không khớp mã kiểm chứng SHA-256 (có dấu hiệu bị thay đổi hoặc hỏng dữ liệu).");
        }

        await _auditLogService.RecordAsync(
            beneficiaryId,
            "Beneficiary_Document_Download",
            "AssetDocument",
            doc.DocumentId,
            AuditResults.Success,
            cancellationToken);

        return new FileDownloadDto
        {
            Content = new MemoryStream(contentBytes),
            FileName = doc.FileName,
            ContentType = _fileStorageService.ResolveContentType(doc.FileName)
        };
    }

    public async Task<DocumentIntegrityResultDto> VerifyAssetDocumentIntegrityAsync(
        int handoverId,
        int documentId,
        CancellationToken cancellationToken = default)
    {
        var beneficiaryId = _currentUserService.RequireRole(RoleNames.Beneficiary);
        await RequireOwnedCaseAsync(handoverId, beneficiaryId, "Beneficiary_Document_Verify_Integrity", cancellationToken);
        await EnsureOtpVerifiedAsync(beneficiaryId, handoverId, "Beneficiary_Document_Verify_Integrity", cancellationToken);

        var doc = await _beneficiaryRepository.GetAssetDocumentForCaseAsync(handoverId, documentId, cancellationToken)
            ?? throw new NotFoundException($"Asset document {documentId} not found for handover case {handoverId}.");

        var contentBytes = await ReadDecryptedDocumentBytesAsync(doc, cancellationToken);
        var computedHash = ComputeSha256Hex(contentBytes);
        var hasStoredHash = !string.IsNullOrWhiteSpace(doc.FileHash);
        var isValid = hasStoredHash && string.Equals(doc.FileHash, computedHash, StringComparison.OrdinalIgnoreCase);

        await _auditLogService.RecordAsync(
            beneficiaryId,
            "Beneficiary_Document_Verify_Integrity",
            "AssetDocument",
            doc.DocumentId,
            isValid ? AuditResults.Success : AuditResults.Failed,
            cancellationToken);

        return new DocumentIntegrityResultDto
        {
            HandoverId = handoverId,
            DocumentId = doc.DocumentId,
            FileName = doc.FileName,
            StoredHash = doc.FileHash,
            ComputedHash = computedHash,
            IsValid = isValid,
            VerifiedAtUtc = DateTime.UtcNow,
            Message = !hasStoredHash
                ? "Tài liệu được tải lên trước khi bật kiểm chứng SHA-256 nên chưa có StoredHash để đối chiếu."
                : isValid
                    ? "Tài liệu toàn vẹn, khớp mã SHA-256 đã lưu khi tải lên."
                    : "Cảnh báo: Mã SHA-256 không khớp với bản gốc đã lưu!"
        };
    }

    private async Task<byte[]> ReadDecryptedDocumentBytesAsync(AssetDocument doc, CancellationToken cancellationToken)
    {
        try
        {
            var storedBytes = await _ownerFileStorageService.ReadFileAsync(doc.StoragePath, cancellationToken);
            if (!doc.IsEncrypted)
            {
                return storedBytes;
            }

            var keyId = _ownerEncryptionService.ExtractKeyId(storedBytes);
            var key = await _assetDocumentRepository.GetKeyByIdAsync(keyId, cancellationToken)
                ?? throw new NotFoundException($"Encryption key {keyId} not found for asset document {doc.DocumentId}.");
            return _ownerEncryptionService.Decrypt(storedBytes, key.EncryptedKey);
        }
        catch (NotFoundException)
        {
            await using var fallbackStream = await _fileStorageService.OpenReadAsync(doc.StoragePath, doc.IsEncrypted, cancellationToken);
            using var ms = new MemoryStream();
            await fallbackStream.CopyToAsync(ms, cancellationToken);
            return ms.ToArray();
        }
    }

    private static string ComputeSha256Hex(byte[] bytes)
        => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public async Task<BeneficiaryReceiptDto> ConfirmReceiptAsync(
        int handoverId,
        ConfirmReceiptRequestDto dto,
        CancellationToken cancellationToken = default)
    {
        var beneficiaryId = _currentUserService.RequireRole(RoleNames.Beneficiary);
        var handoverCase = await RequireOwnedCaseAsync(handoverId, beneficiaryId, "Beneficiary_Confirm_Receipt", cancellationToken);
        await EnsureOtpVerifiedAsync(beneficiaryId, handoverId, "Beneficiary_Confirm_Receipt", cancellationToken);

        EnsureApprovedRequest(handoverCase);

        if (handoverCase.Status == HandoverCaseStatuses.Completed
            || await _beneficiaryRepository.HasReceiptAsync(handoverId, beneficiaryId, cancellationToken))
        {
            throw new ConflictException($"Handover case {handoverId} has already been confirmed.");
        }

        var now = DateTime.UtcNow;
        var receipt = new BeneficiaryReceipt
        {
            HandoverId = handoverId,
            BeneficiaryId = beneficiaryId,
            Status = BeneficiaryReceiptStatuses.Confirmed,
            ConfirmationNote = string.IsNullOrWhiteSpace(dto.ConfirmationNote) ? null : dto.ConfirmationNote.Trim(),
            ConfirmedAt = now
        };

        await using var transaction = await _beneficiaryRepository.BeginTransactionAsync(cancellationToken);
        try
        {
            await _beneficiaryRepository.AddReceiptAsync(receipt, cancellationToken);
            handoverCase.Status = HandoverCaseStatuses.Completed;
            handoverCase.CompletedAt = now;
            await _beneficiaryRepository.SaveChangesAsync(cancellationToken);

            var allDone = await _beneficiaryRepository.AreAllCasesCompletedForRequestAsync(handoverCase.RequestId, cancellationToken);
            if (allDone && handoverCase.Request.Status != HandoverRequestStatuses.Completed)
            {
                handoverCase.Request.Status = HandoverRequestStatuses.Completed;
                handoverCase.Request.CompletedAt = now;
                await _beneficiaryRepository.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }

        await _notificationService.CreateNotificationAsync(
            handoverCase.Request.ExecutorId,
            handoverId,
            "Handover_Receipt_Confirmed",
            "Người thụ hưởng đã xác nhận nhận bàn giao",
            $"Beneficiary đã xác nhận nhận di sản \"{handoverCase.Assignment.Asset.AssetName}\" trong hồ sơ #{handoverId}.",
            cancellationToken);

        await _auditLogService.RecordAsync(
            beneficiaryId,
            "Beneficiary_Confirm_Receipt",
            "BeneficiaryReceipt",
            receipt.ReceiptId,
            AuditResults.Success,
            cancellationToken);

        return new BeneficiaryReceiptDto
        {
            ReceiptId = receipt.ReceiptId,
            HandoverId = receipt.HandoverId,
            BeneficiaryId = receipt.BeneficiaryId,
            Status = receipt.Status,
            ConfirmationNote = receipt.ConfirmationNote,
            ConfirmedAt = receipt.ConfirmedAt
        };
    }

    private async Task<HandoverCase> RequireOwnedCaseAsync(
        int handoverId,
        int beneficiaryId,
        string auditAction,
        CancellationToken cancellationToken)
    {
        var handoverCase = await _beneficiaryRepository.GetCaseByIdWithDetailsAsync(handoverId, cancellationToken)
            ?? throw new NotFoundException($"Handover case {handoverId} not found.");

        if (handoverCase.Assignment.BeneficiaryId != beneficiaryId)
        {
            await _auditLogService.RecordAsync(
                beneficiaryId,
                auditAction,
                "HandoverCase",
                handoverId,
                AuditResults.Denied,
                cancellationToken);
            throw new ForbiddenException("You are not the assigned Beneficiary for this handover case.");
        }

        return handoverCase;
    }

    private async Task EnsureOtpVerifiedAsync(
        int beneficiaryId,
        int handoverId,
        string auditAction,
        CancellationToken cancellationToken)
    {
        if (!IsOtpVerified(beneficiaryId, handoverId))
        {
            await _auditLogService.RecordAsync(
                beneficiaryId,
                auditAction,
                "HandoverCase",
                handoverId,
                AuditResults.Denied,
                cancellationToken);
            throw new ForbiddenException("OTP verification is required before accessing inheritance details or confirming receipt.");
        }
    }

    private static void EnsureApprovedRequest(HandoverCase handoverCase)
    {
        if (handoverCase.Request.Status != HandoverRequestStatuses.Approved
            && handoverCase.Request.Status != HandoverRequestStatuses.Completed)
        {
            throw new ConflictException($"Handover request is not approved (current status: '{handoverCase.Request.Status}').");
        }
    }

    private bool IsOtpVerified(int beneficiaryId, int handoverId)
        => _memoryCache.TryGetValue(GetVerifiedCacheKey(beneficiaryId, handoverId), out bool verified) && verified;

    private static string GetChallengeCacheKey(int userId, int handoverId) => $"otp:challenge:{userId}:{handoverId}";
    private static string GetVerifiedCacheKey(int userId, int handoverId) => $"otp:verified:{userId}:{handoverId}";

    private static byte[] HashOtp(string otp)
        => SHA256.HashData(Encoding.UTF8.GetBytes(otp));

    private sealed record OtpChallengeEntry(byte[] OtpHash, DateTime ExpiresAtUtc, int FailedAttempts);
}
