using DigitalVault.BLL.Common;
using DigitalVault.BLL.DTOs.Common;
using DigitalVault.BLL.DTOs.Handover;
using DigitalVault.BLL.Exceptions;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public class ExecutorHandoverService : IExecutorHandoverService
{
    private readonly IHandoverRequestRepository _requestRepository;
    private readonly IUserRepository _userRepository;
    private readonly IFileStorageService _fileStorageService;
    private readonly INotificationService _notificationService;
    private readonly IAuditLogService _auditLogService;
    private readonly ICurrentUserService _currentUserService;
    private readonly IExecutorAssignmentRepository _executorAssignmentRepository;

    public ExecutorHandoverService(
        IHandoverRequestRepository requestRepository,
        IUserRepository userRepository,
        IFileStorageService fileStorageService,
        INotificationService notificationService,
        IAuditLogService auditLogService,
        ICurrentUserService currentUserService,
        IExecutorAssignmentRepository executorAssignmentRepository)
    {
        _requestRepository = requestRepository;
        _userRepository = userRepository;
        _fileStorageService = fileStorageService;
        _notificationService = notificationService;
        _auditLogService = auditLogService;
        _currentUserService = currentUserService;
        _executorAssignmentRepository = executorAssignmentRepository;
    }

    public async Task<List<HandoverRequestSummaryDto>> GetMyRequestsAsync(string? status, CancellationToken cancellationToken = default)
    {
        var executorId = _currentUserService.RequireRole(RoleNames.Executor);
        var items = await _requestRepository.GetByExecutorIdAsync(executorId, status, cancellationToken);
        return items.Select(HandoverMapper.ToSummaryDto).ToList();
    }

    public async Task<HandoverRequestDetailDto> GetMyRequestDetailAsync(int requestId, CancellationToken cancellationToken = default)
    {
        var executorId = _currentUserService.RequireRole(RoleNames.Executor);
        var request = await RequireOwnedRequestAsync(requestId, executorId, cancellationToken);
        return HandoverMapper.ToDetailDto(request);
    }

    public async Task<List<HandoverDocumentDto>> GetDocumentsAsync(int requestId, CancellationToken cancellationToken = default)
    {
        var executorId = _currentUserService.RequireRole(RoleNames.Executor);
        var request = await RequireOwnedRequestAsync(requestId, executorId, cancellationToken);
        return request.HandoverDocuments
            .OrderByDescending(d => d.CreatedAt)
            .Select(HandoverMapper.ToDocumentDto)
            .ToList();
    }

    public async Task<HandoverDocumentDto> UploadDocumentAsync(
        int requestId,
        Stream fileStream,
        string fileName,
        bool encrypt,
        CancellationToken cancellationToken = default)
    {
        var executorId = _currentUserService.RequireRole(RoleNames.Executor);
        var request = await RequireOwnedRequestAsync(requestId, executorId, cancellationToken);

        EnsureEditableStatus(request);

        var assignment = await _executorAssignmentRepository.GetLatestForVaultExecutorAsync(request.VaultId, executorId, cancellationToken);
        if (assignment != null && !assignment.CanUploadDocuments)
        {
            throw new ForbiddenException("Your executor assignment does not permit uploading handover documents.");
        }

        var safeFileName = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(safeFileName))
        {
            throw new BadRequestException("File name is required.");
        }

        if (fileStream == Stream.Null || (fileStream.CanSeek && fileStream.Length == 0))
        {
            throw new BadRequestException("Uploaded file cannot be empty.");
        }

        var storagePath = await _fileStorageService.SaveAsync(fileStream, safeFileName, encrypt, cancellationToken);
        var now = DateTime.UtcNow;
        var extension = Path.GetExtension(safeFileName).TrimStart('.').ToLowerInvariant();

        var doc = new HandoverDocument
        {
            RequestId = requestId,
            FileName = safeFileName,
            FileType = string.IsNullOrWhiteSpace(extension) ? "bin" : extension,
            StoragePath = storagePath,
            IsEncrypted = encrypt,
            UploadedBy = executorId,
            CreatedAt = now,
            UpdatedAt = now
        };

        try
        {
            await _requestRepository.AddDocumentAsync(doc, cancellationToken);
            await _requestRepository.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await _fileStorageService.DeleteIfExistsAsync(storagePath, cancellationToken);
            throw;
        }

        await _auditLogService.RecordAsync(
            executorId,
            "Handover_Document_Upload",
            "HandoverDocument",
            doc.HandoverDocumentId,
            AuditResults.Success,
            cancellationToken);

        return HandoverMapper.ToDocumentDto(doc);
    }

    public async Task<FileDownloadDto> DownloadDocumentAsync(int requestId, int documentId, CancellationToken cancellationToken = default)
    {
        var executorId = _currentUserService.RequireRole(RoleNames.Executor);
        await RequireOwnedRequestAsync(requestId, executorId, cancellationToken);

        var doc = await _requestRepository.GetDocumentByIdAsync(requestId, documentId, cancellationToken)
            ?? throw new NotFoundException($"Handover document {documentId} not found.");

        var stream = await _fileStorageService.OpenReadAsync(doc.StoragePath, doc.IsEncrypted, cancellationToken);

        await _auditLogService.RecordAsync(
            executorId,
            "Handover_Document_Download",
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

    public async Task DeleteDocumentAsync(int requestId, int documentId, CancellationToken cancellationToken = default)
    {
        var executorId = _currentUserService.RequireRole(RoleNames.Executor);
        var request = await RequireOwnedRequestAsync(requestId, executorId, cancellationToken);

        EnsureEditableStatus(request);

        var doc = await _requestRepository.GetDocumentByIdAsync(requestId, documentId, cancellationToken)
            ?? throw new NotFoundException($"Handover document {documentId} not found.");

        var storagePath = doc.StoragePath;
        _requestRepository.RemoveDocument(doc);
        await _requestRepository.SaveChangesAsync(cancellationToken);
        await _fileStorageService.DeleteIfExistsAsync(storagePath, cancellationToken);

        await _auditLogService.RecordAsync(
            executorId,
            "Handover_Document_Delete",
            "HandoverDocument",
            documentId,
            AuditResults.Success,
            cancellationToken);
    }

    public async Task<HandoverRequestDetailDto> SubmitRequestAsync(int requestId, CancellationToken cancellationToken = default)
    {
        var executorId = _currentUserService.RequireRole(RoleNames.Executor);
        var request = await RequireOwnedRequestAsync(requestId, executorId, cancellationToken);

        EnsureEditableStatus(request);

        var assignment = await _executorAssignmentRepository.GetLatestForVaultExecutorAsync(request.VaultId, executorId, cancellationToken);
        if (assignment != null && !assignment.CanSubmitHandover)
        {
            throw new ForbiddenException("Your executor assignment does not permit submitting handover requests.");
        }

        if (request.HandoverDocuments.Count == 0)
        {
            await _auditLogService.RecordAsync(
                executorId,
                "Handover_Request_Submit",
                "HandoverRequest",
                requestId,
                AuditResults.Failed,
                cancellationToken);
            throw new BadRequestException("At least one handover document is required before submitting.");
        }

        request.Status = HandoverRequestStatuses.Submitted;
        request.SubmittedAt = DateTime.UtcNow;
        await _requestRepository.SaveChangesAsync(cancellationToken);

        var verifierIds = await _userRepository.GetActiveUserIdsByRoleAsync(RoleNames.Verifier, cancellationToken);
        await _notificationService.CreateNotificationsForUsersAsync(
            verifierIds,
            null,
            "Handover_Submitted",
            "Hồ sơ bàn giao mới cần thẩm định",
            $"Executor đã nộp hồ sơ bàn giao #{requestId} cho két \"{request.Vault.VaultName}\".",
            cancellationToken);

        await _auditLogService.RecordAsync(
            executorId,
            "Handover_Request_Submit",
            "HandoverRequest",
            requestId,
            AuditResults.Success,
            cancellationToken);

        return HandoverMapper.ToDetailDto(request);
    }

    private async Task<HandoverRequest> RequireOwnedRequestAsync(int requestId, int executorId, CancellationToken cancellationToken)
    {
        var request = await _requestRepository.GetByIdWithDetailsAsync(requestId, cancellationToken)
            ?? throw new NotFoundException($"Handover request {requestId} not found.");

        if (request.ExecutorId != executorId)
        {
            await _auditLogService.RecordAsync(
                executorId,
                "Handover_Request_Access",
                "HandoverRequest",
                requestId,
                AuditResults.Denied,
                cancellationToken);
            throw new ForbiddenException("You are not assigned as the Executor for this handover request.");
        }

        return request;
    }

    private static void EnsureEditableStatus(HandoverRequest request)
    {
        if (request.Status != HandoverRequestStatuses.Draft
            && request.Status != HandoverRequestStatuses.NeedMoreInfo)
        {
            throw new ConflictException($"Handover request in status '{request.Status}' cannot be modified or submitted.");
        }
    }
}
