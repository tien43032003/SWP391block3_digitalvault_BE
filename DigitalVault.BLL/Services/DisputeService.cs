using DigitalVault.BLL.Common;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Exceptions;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public class DisputeService : IDisputeService
{
    private readonly IDisputeRepository _disputeRepository;
    private readonly IHandoverRequestRepository _requestRepository;
    private readonly IUserRepository _userRepository;
    private readonly INotificationService _notificationService;
    private readonly IAuditLogService _auditLogService;
    private readonly ICurrentUserService _currentUserService;

    public DisputeService(
        IDisputeRepository disputeRepository,
        IHandoverRequestRepository requestRepository,
        IUserRepository userRepository,
        INotificationService notificationService,
        IAuditLogService auditLogService,
        ICurrentUserService currentUserService)
    {
        _disputeRepository = disputeRepository;
        _requestRepository = requestRepository;
        _userRepository = userRepository;
        _notificationService = notificationService;
        _auditLogService = auditLogService;
        _currentUserService = currentUserService;
    }

    public async Task<List<HandoverDisputeDto>> GetByRequestIdAsync(int requestId, CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.RequireUserId();
        var request = await _requestRepository.GetByIdWithDetailsAsync(requestId, cancellationToken)
            ?? throw new NotFoundException($"Handover request {requestId} not found.");

        EnsureCanViewRequestDisputes(request, userId);

        var disputes = await _disputeRepository.GetByRequestIdAsync(requestId, cancellationToken);
        return disputes.Select(MapToDto).ToList();
    }

    public async Task<HandoverDisputeDto> RaiseDisputeAsync(int requestId, CreateDisputeRequestDto dto, CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.RequireUserId();
        var request = await _requestRepository.GetByIdWithDetailsAsync(requestId, cancellationToken)
            ?? throw new NotFoundException($"Handover request {requestId} not found.");

        var isOwner = request.Vault.OwnerId == userId;
        var isExecutor = request.ExecutorId == userId;
        var isBeneficiary = request.HandoverCases.Any(hc => hc.Assignment.BeneficiaryId == userId);

        if (!isOwner && !isExecutor && !isBeneficiary)
        {
            await _auditLogService.RecordAsync(userId, "Dispute_Raise", "HandoverRequest", requestId, AuditResults.Denied, cancellationToken);
            throw new ForbiddenException("Chỉ chủ két, người thi hành hoặc người thụ hưởng liên quan mới được tạo tranh chấp.");
        }

        if (request.Status == HandoverRequestStatuses.Cancelled || request.Status == HandoverRequestStatuses.Rejected)
        {
            throw new ConflictException($"Không thể tạo tranh chấp cho hồ sơ ở trạng thái '{request.Status}'.");
        }

        var existingDisputes = await _disputeRepository.GetByRequestIdAsync(requestId, cancellationToken);
        if (existingDisputes.Any(d =>
                d.RaisedBy == userId
                && d.HandoverId == dto.HandoverId
                && (d.Status == DisputeStatuses.Open || d.Status == DisputeStatuses.Voting)))
        {
            throw new ConflictException("Bạn đã có một khiếu nại đang mở cho hồ sơ này.");
        }

        if (dto.HandoverId.HasValue)
        {
            var targetCase = request.HandoverCases.FirstOrDefault(hc => hc.HandoverId == dto.HandoverId.Value)
                ?? throw new NotFoundException($"Handover case {dto.HandoverId.Value} không thuộc hồ sơ {requestId}.");

            if (targetCase.Status == DomainStatuses.HandoverCase.Completed)
            {
                throw new ConflictException("Hồ sơ thừa kế này đã hoàn tất, không thể đóng băng.");
            }
        }

        var now = DateTime.UtcNow;
        var dispute = new HandoverDispute
        {
            RequestId = requestId,
            HandoverId = dto.HandoverId,
            RaisedBy = userId,
            DisputeType = dto.DisputeType.Trim(),
            Reason = dto.Reason.Trim(),
            Status = DisputeStatuses.Open,
            CreatedAt = now
        };

        var casesToFreeze = dto.HandoverId.HasValue
            ? request.HandoverCases.Where(hc => hc.HandoverId == dto.HandoverId.Value && hc.Status == DomainStatuses.HandoverCase.InProgress)
            : request.HandoverCases.Where(hc => hc.Status == DomainStatuses.HandoverCase.InProgress);

        foreach (var hc in casesToFreeze)
        {
            hc.Status = DomainStatuses.HandoverCase.Frozen;
        }

        await _disputeRepository.AddAsync(dispute, cancellationToken);
        await _disputeRepository.SaveChangesAsync(cancellationToken);

        var notifyUserIds = new List<int> { request.Vault.OwnerId, request.ExecutorId };
        notifyUserIds.AddRange(request.HandoverCases.Select(hc => hc.Assignment.BeneficiaryId));
        notifyUserIds.AddRange(await _userRepository.GetActiveUserIdsByRoleAsync(RoleNames.Verifier, cancellationToken));

        await _notificationService.CreateNotificationsForUsersAsync(
            notifyUserIds.Where(id => id != userId),
            dto.HandoverId,
            "Handover_Dispute_Raised",
            "Phát sinh tranh chấp bàn giao di sản",
            $"Hồ sơ #{requestId} vừa có tranh chấp mới ({dispute.DisputeType}). Các hồ sơ liên quan đã tạm đóng băng để chờ xử lý.",
            cancellationToken);

        await _auditLogService.RecordAsync(userId, "Dispute_Raise", "HandoverDispute", dispute.DisputeId, AuditResults.Success, cancellationToken);

        var created = await _disputeRepository.GetByIdWithDetailsAsync(dispute.DisputeId, cancellationToken) ?? dispute;
        return MapToDto(created);
    }

    public async Task<HandoverDisputeDto> CastVoteAsync(int disputeId, CastDisputeVoteRequestDto dto, CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.RequireUserId();
        var dispute = await _disputeRepository.GetByIdWithDetailsAsync(disputeId, cancellationToken)
            ?? throw new NotFoundException($"Dispute {disputeId} not found.");

        if (dispute.Status != DisputeStatuses.Open && dispute.Status != DisputeStatuses.Voting)
        {
            throw new ConflictException($"Tranh chấp đã ở trạng thái '{dispute.Status}', không thể bỏ phiếu thêm.");
        }

        var canVote = dispute.Request.Vault.OwnerId == userId
            || dispute.Request.ExecutorId == userId
            || dispute.Request.HandoverCases.Any(hc => hc.Assignment.BeneficiaryId == userId);

        if (!canVote)
        {
            await _auditLogService.RecordAsync(userId, "Dispute_Vote", "HandoverDispute", disputeId, AuditResults.Denied, cancellationToken);
            throw new ForbiddenException("Bạn không thuộc các bên liên quan để bỏ phiếu cho tranh chấp này.");
        }

        if (dto.Decision is not (DisputeDecisions.SupportDispute or DisputeDecisions.RejectDispute or DisputeDecisions.Abstain))
        {
            throw new BadRequestException("Decision phải là Support_Dispute, Reject_Dispute hoặc Abstain.");
        }

        if (await _disputeRepository.HasUserVotedAsync(disputeId, userId, cancellationToken))
        {
            throw new ConflictException("Bạn đã bỏ phiếu cho tranh chấp này rồi.");
        }

        var vote = new DisputeVote
        {
            DisputeId = disputeId,
            VoterId = userId,
            Decision = dto.Decision,
            Comment = string.IsNullOrWhiteSpace(dto.Comment) ? null : dto.Comment.Trim(),
            VotedAt = DateTime.UtcNow
        };

        dispute.Status = DisputeStatuses.Voting;
        await _disputeRepository.AddVoteAsync(vote, cancellationToken);
        await _disputeRepository.SaveChangesAsync(cancellationToken);

        await _auditLogService.RecordAsync(userId, "Dispute_Vote", "HandoverDispute", disputeId, AuditResults.Success, cancellationToken);

        var updated = await _disputeRepository.GetByIdWithDetailsAsync(disputeId, cancellationToken) ?? dispute;
        return MapToDto(updated);
    }

    public async Task<HandoverDisputeDto> ResolveDisputeAsync(int disputeId, ResolveDisputeRequestDto dto, CancellationToken cancellationToken = default)
    {
        var resolverId = _currentUserService.RequireUserId();
        if (!_currentUserService.IsInRole(RoleNames.Verifier) && !_currentUserService.IsInRole(RoleNames.Admin))
        {
            await _auditLogService.RecordAsync(resolverId, "Dispute_Resolve", "HandoverDispute", disputeId, AuditResults.Denied, cancellationToken);
            throw new ForbiddenException("Chỉ Verifier hoặc Admin mới có quyền phân giải tranh chấp.");
        }

        var dispute = await _disputeRepository.GetByIdWithDetailsAsync(disputeId, cancellationToken)
            ?? throw new NotFoundException($"Dispute {disputeId} not found.");

        if (dispute.Status != DisputeStatuses.Open && dispute.Status != DisputeStatuses.Voting)
        {
            throw new ConflictException($"Tranh chấp đã được xử lý trước đó với trạng thái '{dispute.Status}'.");
        }

        if (dto.ResolutionStatus is not (DisputeStatuses.Resolved or DisputeStatuses.Dismissed))
        {
            throw new BadRequestException("ResolutionStatus phải là Resolved hoặc Dismissed.");
        }

        var now = DateTime.UtcNow;
        dispute.Status = dto.ResolutionStatus;
        dispute.ResolutionNote = dto.ResolutionNote.Trim();
        dispute.ResolvedBy = resolverId;
        dispute.ResolvedAt = now;

        var frozenCases = dispute.HandoverId.HasValue
            ? dispute.Request.HandoverCases.Where(hc => hc.HandoverId == dispute.HandoverId.Value && hc.Status == DomainStatuses.HandoverCase.Frozen)
            : dispute.Request.HandoverCases.Where(hc => hc.Status == DomainStatuses.HandoverCase.Frozen);

        foreach (var hc in frozenCases)
        {
            if (dto.CancelFrozenCases && dto.ResolutionStatus == DisputeStatuses.Resolved)
            {
                hc.Status = DomainStatuses.HandoverCase.Cancelled;
            }
            else if (!await _disputeRepository.HasOtherOpenDisputeForCaseAsync(hc.HandoverId, disputeId, cancellationToken))
            {
                hc.Status = DomainStatuses.HandoverCase.InProgress;
            }
        }

        await _disputeRepository.SaveChangesAsync(cancellationToken);

        var notifyIds = new List<int> { dispute.RaisedBy, dispute.Request.ExecutorId };
        notifyIds.AddRange(dispute.Request.HandoverCases.Select(hc => hc.Assignment.BeneficiaryId));

        await _notificationService.CreateNotificationsForUsersAsync(
            notifyIds.Where(id => id != resolverId),
            dispute.HandoverId,
            "Handover_Dispute_Resolved",
            "Tranh chấp bàn giao đã được phân giải",
            $"Tranh chấp #{disputeId} đã chuyển sang '{dispute.Status}'. Ghi chú: {dispute.ResolutionNote}",
            cancellationToken);

        await _auditLogService.RecordAsync(resolverId, "Dispute_Resolve", "HandoverDispute", disputeId, AuditResults.Success, cancellationToken);

        var updated = await _disputeRepository.GetByIdWithDetailsAsync(disputeId, cancellationToken) ?? dispute;
        return MapToDto(updated);
    }

    private void EnsureCanViewRequestDisputes(HandoverRequest request, int userId)
    {
        if (_currentUserService.IsInRole(RoleNames.Verifier) || _currentUserService.IsInRole(RoleNames.Admin))
        {
            return;
        }

        var isParticipant = request.Vault.OwnerId == userId
            || request.ExecutorId == userId
            || request.HandoverCases.Any(hc => hc.Assignment.BeneficiaryId == userId);

        if (!isParticipant)
        {
            throw new ForbiddenException("Bạn không có quyền xem danh sách tranh chấp của hồ sơ này.");
        }
    }

    private static HandoverDisputeDto MapToDto(HandoverDispute d)
    {
        var cases = d.Request?.HandoverCases ?? [];
        var relevantCases = d.HandoverId.HasValue
            ? cases.Where(hc => hc.HandoverId == d.HandoverId.Value)
            : cases;
        var raisedAssignment = relevantCases
            .Select(hc => hc.Assignment)
            .FirstOrDefault(a => a.BeneficiaryId == d.RaisedBy);
        var coOwners = cases
            .Select(hc => hc.Assignment)
            .Where(a => a != null)
            .GroupBy(a => a.BeneficiaryId)
            .Select(g => g.OrderBy(a => a.Tier).First())
            .Select(a => new DisputeCoOwnerDto
            {
                FullName = a.Beneficiary?.FullName ?? string.Empty,
                RelationshipType = a.RelationshipType,
                Tier = a.Tier
            })
            .OrderBy(c => c.Tier)
            .ThenBy(c => c.FullName)
            .ToList();

        return new()
        {
            DisputeId = d.DisputeId,
            RequestId = d.RequestId,
            HandoverId = d.HandoverId,
            RaisedBy = d.RaisedBy,
            RaisedByName = d.RaisedByNavigation?.FullName ?? string.Empty,
            RaisedByRelationship = raisedAssignment?.RelationshipType,
            RaisedByTier = raisedAssignment?.Tier,
            DisputeType = d.DisputeType,
            Reason = d.Reason,
            Status = d.Status,
            ResolutionNote = d.ResolutionNote,
            ResolvedBy = d.ResolvedBy,
            ResolvedByName = d.ResolvedByNavigation?.FullName,
            CreatedAt = d.CreatedAt,
            DueAt = d.CreatedAt.AddDays(7),
            ResolvedAt = d.ResolvedAt,
            CoOwners = coOwners,
            Votes = d.DisputeVotes
                .OrderBy(v => v.VotedAt)
                .Select(v => new DisputeVoteDto
                {
                    VoteId = v.VoteId,
                    DisputeId = v.DisputeId,
                    VoterId = v.VoterId,
                    VoterName = v.Voter?.FullName ?? string.Empty,
                    Decision = v.Decision,
                    Comment = v.Comment,
                    VotedAt = v.VotedAt
                })
                .ToList()
        };
    }
}
