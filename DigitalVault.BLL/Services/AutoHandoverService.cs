using System.Security.Cryptography;
using DigitalVault.BLL.Common;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;
using Microsoft.Extensions.Logging;

namespace DigitalVault.BLL.Services;

public class AutoHandoverService : IAutoHandoverService
{
    private readonly IProofOfLifeRepository _proofOfLifeRepository;
    private readonly IHandoverRequestRepository _handoverRequestRepository;
    private readonly IUserRepository _userRepository;
    private readonly INotificationService _notificationService;
    private readonly IEmailService _emailService;
    private readonly IAuditLogService _auditLogService;
    private readonly ILogger<AutoHandoverService> _logger;

    public AutoHandoverService(
        IProofOfLifeRepository proofOfLifeRepository,
        IHandoverRequestRepository handoverRequestRepository,
        IUserRepository userRepository,
        INotificationService notificationService,
        IEmailService emailService,
        IAuditLogService auditLogService,
        ILogger<AutoHandoverService> logger)
    {
        _proofOfLifeRepository = proofOfLifeRepository;
        _handoverRequestRepository = handoverRequestRepository;
        _userRepository = userRepository;
        _notificationService = notificationService;
        _emailService = emailService;
        _auditLogService = auditLogService;
        _logger = logger;
    }

    public async Task<int> ProcessInactivitySchedulesAsync(CancellationToken cancellationToken = default)
    {
        var utcNow = DateTime.UtcNow;
        var dueSchedules = await _proofOfLifeRepository.GetDueOrGracePeriodSchedulesAsync(utcNow, cancellationToken);
        var processedCount = 0;

        foreach (var schedule in dueSchedules)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                var graceDeadline = schedule.NextPingDue.AddDays(schedule.GracePeriodDays);

                if (string.Equals(schedule.Status, "Active", StringComparison.OrdinalIgnoreCase) && utcNow >= schedule.NextPingDue)
                {
                    await EnterGracePeriodAsync(schedule, utcNow, graceDeadline, cancellationToken);
                    processedCount++;
                }

                if (string.Equals(schedule.Status, "GracePeriod", StringComparison.OrdinalIgnoreCase) && utcNow >= graceDeadline)
                {
                    await TriggerAutoHandoverAsync(schedule, utcNow, cancellationToken);
                    processedCount++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error processing inactivity schedule CheckId {CheckId} for UserId {UserId}.", schedule.CheckId, schedule.UserId);
            }
        }

        return processedCount;
    }

    private async Task EnterGracePeriodAsync(ProofOfLife schedule, DateTime utcNow, DateTime graceDeadline, CancellationToken cancellationToken)
    {
        schedule.Status = "GracePeriod";
        schedule.MissedCount += 1;
        schedule.UpdatedAt = utcNow;

        await _proofOfLifeRepository.UpdateAsync(schedule, cancellationToken);

        await _notificationService.CreateNotificationAsync(
            schedule.UserId,
            null,
            "CheckIn_GracePeriod_Reminder",
            "Nhắc nhở check-in hoạt động",
            $"Bạn đã quá hạn check-in định kỳ ({schedule.NextPingDue:yyyy-MM-dd}). Vui lòng check-in trước {graceDeadline:yyyy-MM-dd} để tránh hệ thống tự động kích hoạt bàn giao.",
            cancellationToken);

        if (!string.IsNullOrWhiteSpace(schedule.User?.Email))
        {
            await _emailService.SendCheckInReminderEmailAsync(
                schedule.User.Email,
                schedule.User.FullName,
                schedule.NextPingDue,
                graceDeadline,
                cancellationToken);
        }

        await _auditLogService.RecordAsync(
            schedule.UserId,
            "CHECK_IN_GRACE_PERIOD_ENTERED",
            "PROOF_OF_LIFE",
            schedule.CheckId,
            AuditResults.Success,
            cancellationToken);
    }

    private async Task TriggerAutoHandoverAsync(ProofOfLife schedule, DateTime utcNow, CancellationToken cancellationToken)
    {
        var activeVaults = await _handoverRequestRepository.GetActiveVaultsForAutoHandoverAsync(schedule.UserId, cancellationToken);
        var createdRequests = new List<HandoverRequest>();

        foreach (var vault in activeVaults)
        {
            var assignments = await _handoverRequestRepository.GetActiveAssignmentsByVaultAsync(vault.VaultId, cancellationToken);
            if (assignments.Count == 0)
            {
                continue;
            }

            var beneficiaryIds = assignments.Select(a => a.BeneficiaryId).ToHashSet();
            var executorId = await ResolveExecutorIdAsync(vault.VaultId, schedule.UserId, beneficiaryIds, cancellationToken);
            if (!executorId.HasValue)
            {
                _logger.LogWarning("Auto-handover skipped for VaultId {VaultId}: no eligible Executor found.", vault.VaultId);
                continue;
            }

            var assignmentIds = assignments.Select(a => a.AssignmentId).ToList();
            var request = await _handoverRequestRepository.CreateAutoInactivityRequestAsync(
                vault.VaultId,
                executorId.Value,
                schedule.CheckId,
                assignmentIds,
                cancellationToken);

            if (request == null)
            {
                continue;
            }

            createdRequests.Add(request);

            await _notificationService.CreateNotificationAsync(
                executorId.Value,
                null,
                "AutoHandover_Triggered",
                "Hệ thống tự động tạo hồ sơ bàn giao do không hoạt động",
                $"Kho \"{vault.VaultName}\" đã kích hoạt hồ sơ bàn giao tự động (#{request.RequestId}) do chủ sở hữu quá hạn check-in.",
                cancellationToken);

            var notifiedBeneficiaries = assignments
                .Where(a => a.Beneficiary != null)
                .GroupBy(a => a.BeneficiaryId)
                .Select(g => g.First().Beneficiary)
                .ToList();

            foreach (var beneficiary in notifiedBeneficiaries)
            {
                await _notificationService.CreateNotificationAsync(
                    beneficiary.UserId,
                    null,
                    "AutoHandover_Triggered",
                    "Thông báo kích hoạt bàn giao tự động",
                    $"Hồ sơ bàn giao tự động (#{request.RequestId}) cho kho \"{vault.VaultName}\" đã được khởi tạo và đang chờ người thi hành xử lý.",
                    cancellationToken);

                if (!string.IsNullOrWhiteSpace(beneficiary.Email))
                {
                    await _emailService.SendAutoHandoverNotificationEmailAsync(
                        beneficiary.Email,
                        beneficiary.FullName,
                        vault.VaultName,
                        request.RequestId,
                        cancellationToken);
                }
            }

            if (!string.IsNullOrWhiteSpace(schedule.User?.Email))
            {
                await _emailService.SendAutoHandoverNotificationEmailAsync(
                    schedule.User.Email,
                    schedule.User.FullName,
                    vault.VaultName,
                    request.RequestId,
                    cancellationToken);
            }

            await _auditLogService.RecordAsync(
                schedule.UserId,
                "AUTO_INACTIVITY_HANDOVER_TRIGGERED",
                "HANDOVER_REQUESTS",
                request.RequestId,
                AuditResults.Success,
                cancellationToken);
        }

        if (createdRequests.Count > 0 || activeVaults.Count == 0)
        {
            schedule.Status = "Triggered";
            schedule.UpdatedAt = utcNow;
            await _proofOfLifeRepository.UpdateAsync(schedule, cancellationToken);
        }
    }

    private async Task<int?> ResolveExecutorIdAsync(
        int vaultId,
        int ownerId,
        HashSet<int> beneficiaryIds,
        CancellationToken cancellationToken)
    {
        var assigned = await _handoverRequestRepository.GetLatestAssignedExecutorAsync(vaultId, cancellationToken);
        if (assigned?.Executor != null
            && string.Equals(assigned.Executor.Status, DomainStatuses.User.Active, StringComparison.OrdinalIgnoreCase)
            && assigned.ExecutorId != ownerId
            && !beneficiaryIds.Contains(assigned.ExecutorId))
        {
            return assigned.ExecutorId;
        }

        var executors = await _userRepository.GetActiveUsersByRoleAsync(DomainStatuses.Role.Executor, cancellationToken);
        var eligible = executors
            .Where(e => e.UserId != ownerId && !beneficiaryIds.Contains(e.UserId))
            .ToList();

        if (eligible.Count == 0)
        {
            return null;
        }

        var index = RandomNumberGenerator.GetInt32(eligible.Count);
        return eligible[index].UserId;
    }
}
