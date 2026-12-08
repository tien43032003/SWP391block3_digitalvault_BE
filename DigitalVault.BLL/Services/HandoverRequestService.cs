using System.Security.Cryptography;
using DigitalVault.BLL.Common;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Exceptions;
using DigitalVault.BLL.Interfaces;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public class HandoverRequestService : IHandoverRequestService
{
    private readonly IOwnerContextService _ownerContext;
    private readonly IHandoverRequestRepository _handoverRepository;
    private readonly IUserRepository _userRepository;

    public HandoverRequestService(
        IOwnerContextService ownerContext,
        IHandoverRequestRepository handoverRepository,
        IUserRepository userRepository)
    {
        _ownerContext = ownerContext;
        _handoverRepository = handoverRepository;
        _userRepository = userRepository;
    }

    public async Task<IReadOnlyList<HandoverRequestDto>> GetMyRequestsAsync(int? vaultId, string? status, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);

        if (vaultId.HasValue)
        {
            await _ownerContext.GetOwnedVaultAsync(vaultId.Value, ownerId, cancellationToken: cancellationToken);
        }

        var requests = await _handoverRepository.GetByOwnerIdAsync(ownerId, vaultId, status, cancellationToken);
        return requests.Select(r => MapToDto(r, null)).ToList();
    }

    public async Task<HandoverRequestDto> GetByIdAsync(int requestId, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var request = await _handoverRepository.GetByIdWithDetailsAsync(requestId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy hồ sơ bàn giao với mã {requestId}.");

        if (request.Vault.OwnerId != ownerId)
        {
            throw new ForbiddenException("Bạn không có quyền xem hồ sơ bàn giao này.");
        }

        return MapToDto(request, null);
    }

    public async Task<HandoverRequestDto> CreateDraftAsync(CreateHandoverRequestDto dto, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var vault = await _ownerContext.GetOwnedVaultAsync(dto.VaultId, ownerId, requireActive: true, cancellationToken);

        if (await _handoverRepository.HasOpenRequestForVaultAsync(vault.VaultId, cancellationToken))
        {
            throw new ConflictException("Kho này đã có một hồ sơ bàn giao đang mở (Draft/Submitted/In_Progress).");
        }

        var activeAssignments = await _handoverRepository.GetActiveAssignmentsByVaultAsync(vault.VaultId, cancellationToken);
        if (activeAssignments.Count == 0)
        {
            throw new BadRequestException("Kho chưa có tài sản và phân bổ người thụ hưởng đang hoạt động để tạo hồ sơ bàn giao.");
        }

        var activeBeneficiaryIds = activeAssignments
            .Select(a => a.BeneficiaryId)
            .ToHashSet();

        var (selectedExecutor, selectionMode) = await ResolveExecutorForDraftAsync(
            vault,
            ownerId,
            activeBeneficiaryIds,
            dto.ExecutorId,
            cancellationToken);

        var requestType = string.IsNullOrWhiteSpace(dto.RequestType)
            ? "Manual"
            : dto.RequestType.Trim();

        if (requestType.Length > 20)
        {
            throw new BadRequestException("RequestType tối đa 20 ký tự.");
        }

        var now = DateTime.UtcNow;
        var request = new HandoverRequest
        {
            VaultId = vault.VaultId,
            ExecutorId = selectedExecutor.UserId,
            RequestType = requestType,
            Status = DomainStatuses.HandoverRequest.Draft,
            InitiatedAt = now
        };

        var cases = activeAssignments
            .Select(assignment => new HandoverCase
            {
                AssignmentId = assignment.AssignmentId,
                Status = DomainStatuses.HandoverCase.InProgress
            })
            .ToList();

        await _handoverRepository.AddWithCasesAsync(request, cases, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "CREATE_HANDOVER_DRAFT", "HANDOVER_REQUESTS", request.RequestId, cancellationToken: cancellationToken);

        var created = await _handoverRepository.GetByIdWithDetailsAsync(request.RequestId, cancellationToken) ?? request;
        return MapToDto(created, selectionMode);
    }

    public async Task<HandoverRequestDto> CancelAsync(int requestId, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var request = await _handoverRepository.GetByIdWithDetailsAsync(requestId, cancellationToken)
            ?? throw new NotFoundException($"Không tìm thấy hồ sơ bàn giao với mã {requestId}.");

        if (request.Vault.OwnerId != ownerId)
        {
            throw new ForbiddenException("Bạn không có quyền hủy hồ sơ bàn giao này.");
        }

        if (string.Equals(request.Status, DomainStatuses.HandoverRequest.Cancelled, StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException("Hồ sơ bàn giao đã được hủy trước đó.");
        }

        var canCancel = string.Equals(request.Status, DomainStatuses.HandoverRequest.Draft, StringComparison.OrdinalIgnoreCase)
            || string.Equals(request.Status, DomainStatuses.HandoverRequest.Submitted, StringComparison.OrdinalIgnoreCase);

        if (!canCancel)
        {
            throw new BadRequestException("Chỉ có thể hủy hồ sơ bàn giao ở trạng thái Draft hoặc Submitted.");
        }

        await _handoverRepository.CancelWithCasesAsync(request, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "CANCEL_HANDOVER_REQUEST", "HANDOVER_REQUESTS", request.RequestId, cancellationToken: cancellationToken);

        return MapToDto(request, null);
    }

    private async Task<(User Executor, string SelectionMode)> ResolveExecutorForDraftAsync(
        Vault vault,
        int ownerId,
        HashSet<int> activeBeneficiaryIds,
        int? requestedExecutorId,
        CancellationToken cancellationToken)
    {
        var allExecutors = await _userRepository.GetActiveUsersByRoleAsync(DomainStatuses.Role.Executor, cancellationToken);
        var eligibleExecutors = allExecutors
            .Where(u => u.UserId != ownerId && !activeBeneficiaryIds.Contains(u.UserId))
            .ToList();

        var assigned = await _handoverRepository.GetLatestAssignedExecutorAsync(vault.VaultId, cancellationToken);
        if (assigned != null)
        {
            var isAssignedEligible = IsExecutorEligible(assigned.Executor, ownerId, activeBeneficiaryIds);
            if (!isAssignedEligible)
            {
                throw new BadRequestException("Executor được chỉ định cho kho không còn đủ điều kiện thực hiện bàn giao.");
            }

            if (requestedExecutorId.HasValue && requestedExecutorId.Value != assigned.ExecutorId)
            {
                throw new BadRequestException("Kho đã có Executor chỉ định hợp lệ, không thể đổi sang Executor khác khi tạo Draft.");
            }

            return (assigned.Executor, "Assigned");
        }

        if (requestedExecutorId.HasValue)
        {
            var specified = eligibleExecutors.FirstOrDefault(u => u.UserId == requestedExecutorId.Value)
                ?? throw new BadRequestException(
                    "Executor được chọn không đủ điều kiện (phải đang hoạt động, có vai trò Executor, không phải chủ kho và không phải người thụ hưởng của kho).");

            return (specified, "Specified");
        }

        if (eligibleExecutors.Count == 0)
        {
            throw new ConflictException("Không có Executor nào đủ điều kiện trong hệ thống để phân công ngẫu nhiên.");
        }

        var randomIndex = RandomNumberGenerator.GetInt32(eligibleExecutors.Count);
        return (eligibleExecutors[randomIndex], "Random");
    }

    private static bool IsExecutorEligible(User executor, int ownerId, HashSet<int> activeBeneficiaryIds)
    {
        if (!string.Equals(executor.Status, DomainStatuses.User.Active, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (executor.Authentications.Any(authentication => authentication.LockedUntil > DateTime.UtcNow))
        {
            return false;
        }

        if (executor.UserId == ownerId || activeBeneficiaryIds.Contains(executor.UserId))
        {
            return false;
        }

        return executor.Roles.Any(r =>
            string.Equals(r.RoleName, DomainStatuses.Role.Executor, StringComparison.OrdinalIgnoreCase));
    }

    private static HandoverRequestDto MapToDto(HandoverRequest request, string? selectionMode)
        => new()
        {
            RequestId = request.RequestId,
            VaultId = request.VaultId,
            VaultName = request.Vault?.VaultName ?? string.Empty,
            ExecutorId = request.ExecutorId,
            ExecutorName = request.Executor?.FullName ?? string.Empty,
            ExecutorSelectionMode = selectionMode,
            TriggeredByCheckId = request.TriggeredByCheckId,
            RequestType = request.RequestType,
            Status = request.Status,
            InitiatedAt = request.InitiatedAt,
            SubmittedAt = request.SubmittedAt,
            CompletedAt = request.CompletedAt,
            Cases = request.HandoverCases
                .Select(hc => new HandoverCaseDto
                {
                    HandoverId = hc.HandoverId,
                    AssignmentId = hc.AssignmentId,
                    AssetId = hc.Assignment?.AssetId ?? 0,
                    AssetName = hc.Assignment?.Asset?.AssetName ?? string.Empty,
                    BeneficiaryId = hc.Assignment?.BeneficiaryId ?? 0,
                    BeneficiaryName = hc.Assignment?.Beneficiary?.FullName ?? string.Empty,
                    Allocation = hc.Assignment?.Allocation ?? 0m,
                    Status = hc.Status,
                    CompletedAt = hc.CompletedAt
                })
                .ToList()
        };
}
