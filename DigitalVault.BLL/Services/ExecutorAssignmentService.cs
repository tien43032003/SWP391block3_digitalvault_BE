using DigitalVault.BLL.Common;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Exceptions;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public class ExecutorAssignmentService : IExecutorAssignmentService
{
    private readonly IExecutorAssignmentRepository _assignmentRepository;
    private readonly INotificationService _notificationService;
    private readonly IAuditLogService _auditLogService;
    private readonly ICurrentUserService _currentUserService;

    public ExecutorAssignmentService(
        IExecutorAssignmentRepository assignmentRepository,
        INotificationService notificationService,
        IAuditLogService auditLogService,
        ICurrentUserService currentUserService)
    {
        _assignmentRepository = assignmentRepository;
        _notificationService = notificationService;
        _auditLogService = auditLogService;
        _currentUserService = currentUserService;
    }

    public async Task<List<ExecutorAssignmentDetailDto>> GetMyAssignmentsAsync(CancellationToken cancellationToken = default)
    {
        var executorId = _currentUserService.RequireRole(RoleNames.Executor);
        var items = await _assignmentRepository.GetByExecutorIdAsync(executorId, cancellationToken);
        return items.Select(MapToDto).ToList();
    }

    public async Task<ExecutorAssignmentDetailDto> AcceptAssignmentAsync(int assignmentId, CancellationToken cancellationToken = default)
    {
        var executorId = _currentUserService.RequireRole(RoleNames.Executor);
        var assignment = await RequireExecutorOwnedAssignmentAsync(assignmentId, executorId, "Executor_Assignment_Accept", cancellationToken);

        if (assignment.Status != DomainStatuses.ExecutorAssignment.Pending
            && assignment.Status != DomainStatuses.ExecutorAssignment.AutoAssigned)
        {
            throw new ConflictException($"Ủy thác ở trạng thái '{assignment.Status}' không thể chấp nhận.");
        }

        assignment.Status = DomainStatuses.ExecutorAssignment.Accepted;
        assignment.RespondedAt = DateTime.UtcNow;
        await _assignmentRepository.SaveChangesAsync(cancellationToken);

        await _notificationService.CreateNotificationAsync(
            assignment.Vault.OwnerId,
            null,
            "Executor_Assignment_Accepted",
            "Người thi hành đã chấp nhận ủy thác",
            $"{assignment.Executor.FullName} đã đồng ý làm Executor cho két \"{assignment.Vault.VaultName}\".",
            cancellationToken);

        await _auditLogService.RecordAsync(executorId, "Executor_Assignment_Accept", "ExecutorAssignment", assignmentId, AuditResults.Success, cancellationToken);
        return MapToDto(assignment);
    }

    public async Task<ExecutorAssignmentDetailDto> DeclineAssignmentAsync(
        int assignmentId,
        DeclineExecutorAssignmentDto dto,
        CancellationToken cancellationToken = default)
    {
        var executorId = _currentUserService.RequireRole(RoleNames.Executor);
        var assignment = await RequireExecutorOwnedAssignmentAsync(assignmentId, executorId, "Executor_Assignment_Decline", cancellationToken);

        if (assignment.Status != DomainStatuses.ExecutorAssignment.Pending
            && assignment.Status != DomainStatuses.ExecutorAssignment.AutoAssigned)
        {
            throw new ConflictException($"Ủy thác ở trạng thái '{assignment.Status}' không thể từ chối.");
        }

        assignment.Status = DomainStatuses.ExecutorAssignment.Declined;
        assignment.RespondedAt = DateTime.UtcNow;
        await _assignmentRepository.SaveChangesAsync(cancellationToken);

        var reasonSuffix = string.IsNullOrWhiteSpace(dto.Reason) ? string.Empty : $" Lý do: {dto.Reason.Trim()}";
        await _notificationService.CreateNotificationAsync(
            assignment.Vault.OwnerId,
            null,
            "Executor_Assignment_Declined",
            "Người thi hành đã từ chối ủy thác",
            $"{assignment.Executor.FullName} đã từ chối làm Executor cho két \"{assignment.Vault.VaultName}\".{reasonSuffix}",
            cancellationToken);

        await _auditLogService.RecordAsync(executorId, "Executor_Assignment_Decline", "ExecutorAssignment", assignmentId, AuditResults.Success, cancellationToken);
        return MapToDto(assignment);
    }

    public async Task<ExecutorAssignmentDetailDto> UpdateTermsAsync(
        int assignmentId,
        UpdateExecutorAssignmentTermsDto dto,
        CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUserService.RequireRole(DomainStatuses.Role.Owner);
        var assignment = await _assignmentRepository.GetByIdWithDetailsAsync(assignmentId, cancellationToken)
            ?? throw new NotFoundException($"Executor assignment {assignmentId} not found.");

        if (assignment.Vault.OwnerId != ownerId)
        {
            await _auditLogService.RecordAsync(ownerId, "Executor_Assignment_UpdateTerms", "ExecutorAssignment", assignmentId, AuditResults.Denied, cancellationToken);
            throw new ForbiddenException("Chỉ chủ sở hữu két mới được cấu hình quyền và thù lao cho Executor.");
        }

        if (dto.FeeType is not (ExecutorFeeTypes.None or ExecutorFeeTypes.Fixed or ExecutorFeeTypes.Percentage))
        {
            throw new BadRequestException("FeeType phải là None, Fixed hoặc Percentage.");
        }

        if (dto.FeeType == ExecutorFeeTypes.Percentage && dto.FeeAmount > 100m)
        {
            throw new BadRequestException("Nếu FeeType là Percentage thì FeeAmount không được vượt quá 100.");
        }

        assignment.CanSubmitHandover = dto.CanSubmitHandover;
        assignment.CanUploadDocuments = dto.CanUploadDocuments;
        assignment.FeeType = dto.FeeType;
        assignment.FeeAmount = dto.FeeType == ExecutorFeeTypes.None ? 0m : dto.FeeAmount;
        assignment.RewardNote = string.IsNullOrWhiteSpace(dto.RewardNote) ? null : dto.RewardNote.Trim();

        await _assignmentRepository.SaveChangesAsync(cancellationToken);
        await _auditLogService.RecordAsync(ownerId, "Executor_Assignment_UpdateTerms", "ExecutorAssignment", assignmentId, AuditResults.Success, cancellationToken);

        return MapToDto(assignment);
    }

    public async Task<List<ExecutorBenefitDto>> GetMyBenefitsAsync(CancellationToken cancellationToken = default)
    {
        var executorId = _currentUserService.RequireRole(RoleNames.Executor);
        var items = await _assignmentRepository.GetByExecutorIdAsync(executorId, cancellationToken);

        return items.Select(ea => new ExecutorBenefitDto
        {
            ExecutorAssignmentId = ea.ExecutorAssignmentId,
            VaultId = ea.VaultId,
            VaultName = ea.Vault?.VaultName ?? string.Empty,
            AssignmentStatus = ea.Status,
            FeeType = ea.FeeType,
            FeeAmount = ea.FeeAmount,
            RewardNote = ea.RewardNote,
            RewardStatus = ea.RewardStatus
        }).ToList();
    }

    private async Task<ExecutorAssignment> RequireExecutorOwnedAssignmentAsync(
        int assignmentId,
        int executorId,
        string auditAction,
        CancellationToken cancellationToken)
    {
        var assignment = await _assignmentRepository.GetByIdWithDetailsAsync(assignmentId, cancellationToken)
            ?? throw new NotFoundException($"Executor assignment {assignmentId} not found.");

        if (assignment.ExecutorId != executorId)
        {
            await _auditLogService.RecordAsync(executorId, auditAction, "ExecutorAssignment", assignmentId, AuditResults.Denied, cancellationToken);
            throw new ForbiddenException("Bạn không phải Executor của ủy thác này.");
        }

        return assignment;
    }

    private static ExecutorAssignmentDetailDto MapToDto(ExecutorAssignment ea) => new()
    {
        ExecutorAssignmentId = ea.ExecutorAssignmentId,
        VaultId = ea.VaultId,
        VaultName = ea.Vault?.VaultName ?? string.Empty,
        OwnerId = ea.Vault?.OwnerId ?? 0,
        OwnerName = ea.Vault?.Owner?.FullName ?? string.Empty,
        ExecutorId = ea.ExecutorId,
        ExecutorName = ea.Executor?.FullName ?? string.Empty,
        Status = ea.Status,
        CanSubmitHandover = ea.CanSubmitHandover,
        CanUploadDocuments = ea.CanUploadDocuments,
        FeeType = ea.FeeType,
        FeeAmount = ea.FeeAmount,
        RewardNote = ea.RewardNote,
        RewardStatus = ea.RewardStatus,
        AssignedAt = ea.AssignedAt,
        RespondedAt = ea.RespondedAt
    };
}
