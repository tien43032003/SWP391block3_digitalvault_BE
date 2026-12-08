using DigitalVault.BLL.Common;
using DigitalVault.BLL.DTOs.Common;
using DigitalVault.BLL.DTOs.Handover;
using DigitalVault.BLL.Exceptions;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public class LegalVerificationService : ILegalVerificationService
{
    private readonly IHandoverRequestRepository _requestRepository;
    private readonly ILegalVerificationRepository _verificationRepository;
    private readonly IFileStorageService _fileStorageService;
    private readonly INotificationService _notificationService;
    private readonly IAuditLogService _auditLogService;
    private readonly ICurrentUserService _currentUserService;
    private readonly IDisputeRepository _disputeRepository;

    public LegalVerificationService(
        IHandoverRequestRepository requestRepository,
        ILegalVerificationRepository verificationRepository,
        IFileStorageService fileStorageService,
        INotificationService notificationService,
        IAuditLogService auditLogService,
        ICurrentUserService currentUserService,
        IDisputeRepository disputeRepository)
    {
        _requestRepository = requestRepository;
        _verificationRepository = verificationRepository;
        _fileStorageService = fileStorageService;
        _notificationService = notificationService;
        _auditLogService = auditLogService;
        _currentUserService = currentUserService;
        _disputeRepository = disputeRepository;
    }

    public async Task<List<HandoverRequestSummaryDto>> GetQueueAsync(string? status, CancellationToken cancellationToken = default)
    {
        _currentUserService.RequireRole(RoleNames.Verifier);

        var effectiveStatus = string.IsNullOrWhiteSpace(status)
            ? HandoverRequestStatuses.Submitted
            : string.Equals(status, "all", StringComparison.OrdinalIgnoreCase) ? null : status;

        var items = await _requestRepository.GetByStatusAsync(effectiveStatus, cancellationToken);
        return items.Select(HandoverMapper.ToSummaryDto).ToList();
    }

    public async Task<HandoverRequestDetailDto> GetRequestDetailAsync(int requestId, CancellationToken cancellationToken = default)
    {
        _currentUserService.RequireRole(RoleNames.Verifier);
        var request = await _requestRepository.GetByIdWithDetailsAsync(requestId, cancellationToken)
            ?? throw new NotFoundException($"Handover request {requestId} not found.");
        return HandoverMapper.ToDetailDto(request);
    }

    public async Task<FileDownloadDto> DownloadDocumentAsync(int requestId, int documentId, CancellationToken cancellationToken = default)
    {
        var verifierId = _currentUserService.RequireRole(RoleNames.Verifier);
        _ = await _requestRepository.GetByIdWithDetailsAsync(requestId, cancellationToken)
            ?? throw new NotFoundException($"Handover request {requestId} not found.");

        var doc = await _requestRepository.GetDocumentByIdAsync(requestId, documentId, cancellationToken)
            ?? throw new NotFoundException($"Handover document {documentId} not found.");

        var stream = await _fileStorageService.OpenReadAsync(doc.StoragePath, doc.IsEncrypted, cancellationToken);

        await _auditLogService.RecordAsync(
            verifierId,
            "LegalVerification_Document_Download",
            "HandoverDocument",
            doc.HandoverDocumentId,
            AuditResults.Success,
            cancellationToken);

        return new FileDownloadDto
        {
            Content = stream,
            FileName = doc.FileName,
            ContentType = _fileStorageService.ResolveContentType(doc.FileName)
        };
    }

    public async Task<HandoverRequestDetailDto> ApproveAsync(
        int requestId,
        ApproveHandoverRequestDto dto,
        CancellationToken cancellationToken = default)
    {
        var verifierId = _currentUserService.RequireRole(RoleNames.Verifier);
        var request = await RequireSubmittedRequestAsync(requestId, verifierId, "LegalVerification_Approve", cancellationToken);

        if (await _disputeRepository.HasOpenDisputeForRequestAsync(requestId, cancellationToken))
        {
            throw new ConflictException($"Handover request {requestId} has an active dispute and cannot be approved until resolved.");
        }

        var now = DateTime.UtcNow;
        List<HandoverCase> createdCases = [];

        await using var transaction = await _requestRepository.BeginTransactionAsync(cancellationToken);
        try
        {
            request.Status = HandoverRequestStatuses.Approved;

            var verification = new LegalVerification
            {
                RequestId = requestId,
                VerifierId = verifierId,
                Status = LegalVerificationStatuses.Approved,
                Comment = dto.Comment,
                SubmittedAt = request.SubmittedAt ?? now,
                ReviewedAt = now
            };
            await _verificationRepository.AddVerificationAsync(verification, cancellationToken);
            await _verificationRepository.SaveChangesAsync(cancellationToken);

            var signature = new DigitalSignature
            {
                VerificationId = verification.VerificationId,
                SignerId = verifierId,
                SignatureData = string.IsNullOrWhiteSpace(dto.SignatureData)
                    ? $"VERIFIER-{verifierId}-REQ-{requestId}-{now:yyyyMMddHHmmss}"
                    : dto.SignatureData.Trim(),
                CertificateInfo = dto.CertificateInfo,
                Status = "Valid",
                SignedAt = now
            };
            await _verificationRepository.AddDigitalSignatureAsync(signature, cancellationToken);

            var activeAssignments = await _verificationRepository.GetActiveBeneficiaryAssignmentsByVaultAsync(
                request.VaultId,
                cancellationToken);

            var existingAssignmentIds = request.HandoverCases.Select(c => c.AssignmentId).ToHashSet();
            createdCases = activeAssignments
                .Where(a => !existingAssignmentIds.Contains(a.AssignmentId))
                .OrderBy(a => a.Tier)
                .ThenBy(a => a.AssignmentId)
                .Select(a => new HandoverCase
                {
                    RequestId = requestId,
                    AssignmentId = a.AssignmentId,
                    Status = HandoverCaseStatuses.InProgress
                })
                .ToList();

            if (createdCases.Count > 0)
            {
                await _verificationRepository.AddHandoverCasesAsync(createdCases, cancellationToken);
            }

            await _verificationRepository.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }

        await _notificationService.CreateNotificationAsync(
            request.ExecutorId,
            null,
            "Handover_Approved",
            "Hồ sơ bàn giao đã được phê duyệt",
            $"Hồ sơ bàn giao #{requestId} cho két \"{request.Vault.VaultName}\" đã được LegalVerifier phê duyệt.",
            cancellationToken);

        var assignmentLookup = (await _verificationRepository.GetActiveBeneficiaryAssignmentsByVaultAsync(
            request.VaultId,
            cancellationToken)).ToDictionary(a => a.AssignmentId);

        foreach (var handoverCase in createdCases)
        {
            if (assignmentLookup.TryGetValue(handoverCase.AssignmentId, out var assignment))
            {
                await _notificationService.CreateNotificationAsync(
                    assignment.BeneficiaryId,
                    handoverCase.HandoverId,
                    "Handover_Ready",
                    "Di sản số đã sẵn sàng bàn giao",
                    $"Hồ sơ bàn giao #{handoverCase.HandoverId} cho tài sản \"{assignment.Asset.AssetName}\" đã được phê duyệt. Vui lòng xác minh OTP để xem và xác nhận nhận bàn giao.",
                    cancellationToken);
            }
        }

        await _auditLogService.RecordAsync(
            verifierId,
            "LegalVerification_Approve",
            "HandoverRequest",
            requestId,
            AuditResults.Success,
            cancellationToken);

        var updated = await _requestRepository.GetByIdWithDetailsAsync(requestId, cancellationToken)
            ?? request;
        return HandoverMapper.ToDetailDto(updated);
    }

    public Task<HandoverRequestDetailDto> RejectAsync(
        int requestId,
        LegalDecisionCommentDto dto,
        CancellationToken cancellationToken = default)
        => ApplyNegativeDecisionAsync(
            requestId,
            HandoverRequestStatuses.Rejected,
            LegalVerificationStatuses.Rejected,
            "LegalVerification_Reject",
            "Handover_Rejected",
            "Hồ sơ bàn giao bị từ chối",
            $"Hồ sơ bàn giao #{requestId} đã bị từ chối. Lý do: {dto.Comment}",
            dto.Comment,
            cancellationToken);

    public Task<HandoverRequestDetailDto> RequestAdditionalInfoAsync(
        int requestId,
        LegalDecisionCommentDto dto,
        CancellationToken cancellationToken = default)
        => ApplyNegativeDecisionAsync(
            requestId,
            HandoverRequestStatuses.NeedMoreInfo,
            LegalVerificationStatuses.NeedMoreInfo,
            "LegalVerification_RequestAdditionalInfo",
            "Handover_NeedMoreInfo",
            "Yêu cầu bổ sung tài liệu bàn giao",
            $"Hồ sơ bàn giao #{requestId} cần bổ sung thông tin/tài liệu. Ghi chú: {dto.Comment}",
            dto.Comment,
            cancellationToken);

    private async Task<HandoverRequestDetailDto> ApplyNegativeDecisionAsync(
        int requestId,
        string targetRequestStatus,
        string verificationStatus,
        string auditAction,
        string notificationType,
        string notificationTitle,
        string notificationMessage,
        string comment,
        CancellationToken cancellationToken)
    {
        var verifierId = _currentUserService.RequireRole(RoleNames.Verifier);
        var request = await RequireSubmittedRequestAsync(requestId, verifierId, auditAction, cancellationToken);

        var now = DateTime.UtcNow;
        request.Status = targetRequestStatus;

        var verification = new LegalVerification
        {
            RequestId = requestId,
            VerifierId = verifierId,
            Status = verificationStatus,
            Comment = comment.Trim(),
            SubmittedAt = request.SubmittedAt ?? now,
            ReviewedAt = now
        };

        await _verificationRepository.AddVerificationAsync(verification, cancellationToken);
        await _verificationRepository.SaveChangesAsync(cancellationToken);

        await _notificationService.CreateNotificationAsync(
            request.ExecutorId,
            null,
            notificationType,
            notificationTitle,
            notificationMessage,
            cancellationToken);

        await _auditLogService.RecordAsync(
            verifierId,
            auditAction,
            "HandoverRequest",
            requestId,
            AuditResults.Success,
            cancellationToken);

        var updated = await _requestRepository.GetByIdWithDetailsAsync(requestId, cancellationToken)
            ?? request;
        return HandoverMapper.ToDetailDto(updated);
    }

    private async Task<HandoverRequest> RequireSubmittedRequestAsync(
        int requestId,
        int verifierId,
        string auditAction,
        CancellationToken cancellationToken)
    {
        var request = await _requestRepository.GetByIdWithDetailsAsync(requestId, cancellationToken)
            ?? throw new NotFoundException($"Handover request {requestId} not found.");

        if (request.Status != HandoverRequestStatuses.Submitted)
        {
            await _auditLogService.RecordAsync(
                verifierId,
                auditAction,
                "HandoverRequest",
                requestId,
                AuditResults.Failed,
                cancellationToken);
            throw new ConflictException($"Only 'Submitted' handover requests can be reviewed. Current status: '{request.Status}'.");
        }

        return request;
    }
}
