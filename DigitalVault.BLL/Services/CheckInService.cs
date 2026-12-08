using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Exceptions;
using DigitalVault.BLL.Interfaces;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public class CheckInService : ICheckInService
{
    private const int DefaultFrequencyDays = 30;
    private const int DefaultGracePeriodDays = 14;

    private readonly IOwnerContextService _ownerContext;
    private readonly IProofOfLifeRepository _proofOfLifeRepository;

    public CheckInService(
        IOwnerContextService ownerContext,
        IProofOfLifeRepository proofOfLifeRepository)
    {
        _ownerContext = ownerContext;
        _proofOfLifeRepository = proofOfLifeRepository;
    }

    public async Task<CheckInStatusDto> GetMyStatusAsync(CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var schedule = await GetOrCreateScheduleAsync(ownerId, cancellationToken);
        return MapToDto(schedule);
    }

    public async Task<CheckInPingResponseDto> PingAsync(CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var schedule = await GetOrCreateScheduleAsync(ownerId, cancellationToken);

        if (string.Equals(schedule.Status, "Paused", StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException("Lịch check-in đang tạm dừng. Vui lòng kích hoạt lại (resume) trước khi check-in.");
        }

        var now = DateTime.UtcNow;
        schedule.LastPingAt = now;
        schedule.NextPingDue = now.AddDays(schedule.FrequencyDays);
        schedule.Status = "Active";
        schedule.MissedCount = 0;
        schedule.UpdatedAt = now;

        await _proofOfLifeRepository.UpdateAsync(schedule, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "CHECK_IN_PING", "PROOF_OF_LIFE", schedule.CheckId, cancellationToken: cancellationToken);

        var dto = MapToDto(schedule);
        return new CheckInPingResponseDto
        {
            CheckId = dto.CheckId,
            UserId = dto.UserId,
            FrequencyDays = dto.FrequencyDays,
            GracePeriodDays = dto.GracePeriodDays,
            LastPingAt = dto.LastPingAt,
            NextPingDue = dto.NextPingDue,
            GraceDeadline = dto.GraceDeadline,
            Status = dto.Status,
            MissedCount = dto.MissedCount,
            IsOverdue = dto.IsOverdue,
            IsInGracePeriod = dto.IsInGracePeriod,
            CreatedAt = dto.CreatedAt,
            UpdatedAt = dto.UpdatedAt,
            Message = $"Check-in thành công. Hạn check-in tiếp theo là {dto.NextPingDue:yyyy-MM-dd HH:mm:ss} UTC."
        };
    }

    public async Task<CheckInStatusDto> UpdateConfigAsync(UpdateCheckInConfigDto dto, CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var schedule = await GetOrCreateScheduleAsync(ownerId, cancellationToken);

        var now = DateTime.UtcNow;
        schedule.FrequencyDays = dto.FrequencyDays;
        schedule.GracePeriodDays = dto.GracePeriodDays;
        schedule.NextPingDue = schedule.LastPingAt.AddDays(dto.FrequencyDays);
        if (schedule.NextPingDue < now && string.Equals(schedule.Status, "Active", StringComparison.OrdinalIgnoreCase))
        {
            schedule.NextPingDue = now.AddDays(dto.FrequencyDays);
        }
        schedule.UpdatedAt = now;

        await _proofOfLifeRepository.UpdateAsync(schedule, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "UPDATE_CHECK_IN_CONFIG", "PROOF_OF_LIFE", schedule.CheckId, cancellationToken: cancellationToken);

        return MapToDto(schedule);
    }

    public async Task<CheckInStatusDto> PauseAsync(CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var schedule = await GetOrCreateScheduleAsync(ownerId, cancellationToken);

        if (string.Equals(schedule.Status, "Paused", StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException("Lịch check-in đã ở trạng thái tạm dừng.");
        }

        schedule.Status = "Paused";
        schedule.UpdatedAt = DateTime.UtcNow;

        await _proofOfLifeRepository.UpdateAsync(schedule, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "PAUSE_CHECK_IN", "PROOF_OF_LIFE", schedule.CheckId, cancellationToken: cancellationToken);

        return MapToDto(schedule);
    }

    public async Task<CheckInStatusDto> ResumeAsync(CancellationToken cancellationToken = default)
    {
        var ownerId = await _ownerContext.GetCurrentOwnerIdAsync(cancellationToken);
        var schedule = await GetOrCreateScheduleAsync(ownerId, cancellationToken);

        if (string.Equals(schedule.Status, "Active", StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException("Lịch check-in đang ở trạng thái hoạt động.");
        }

        var now = DateTime.UtcNow;
        schedule.Status = "Active";
        schedule.LastPingAt = now;
        schedule.NextPingDue = now.AddDays(schedule.FrequencyDays);
        schedule.MissedCount = 0;
        schedule.UpdatedAt = now;

        await _proofOfLifeRepository.UpdateAsync(schedule, cancellationToken);
        await _ownerContext.LogAuditAsync(ownerId, "RESUME_CHECK_IN", "PROOF_OF_LIFE", schedule.CheckId, cancellationToken: cancellationToken);

        return MapToDto(schedule);
    }

    private async Task<ProofOfLife> GetOrCreateScheduleAsync(int ownerId, CancellationToken cancellationToken)
    {
        var existing = await _proofOfLifeRepository.GetByUserIdAsync(ownerId, cancellationToken);
        if (existing != null)
        {
            return existing;
        }

        var now = DateTime.UtcNow;
        var schedule = new ProofOfLife
        {
            UserId = ownerId,
            FrequencyDays = DefaultFrequencyDays,
            GracePeriodDays = DefaultGracePeriodDays,
            LastPingAt = now,
            NextPingDue = now.AddDays(DefaultFrequencyDays),
            Status = "Active",
            MissedCount = 0,
            CreatedAt = now,
            UpdatedAt = now
        };

        await _proofOfLifeRepository.AddAsync(schedule, cancellationToken);
        return schedule;
    }

    private static CheckInStatusDto MapToDto(ProofOfLife entity)
    {
        var now = DateTime.UtcNow;
        var graceDeadline = entity.NextPingDue.AddDays(entity.GracePeriodDays);
        var isPaused = string.Equals(entity.Status, "Paused", StringComparison.OrdinalIgnoreCase);

        return new CheckInStatusDto
        {
            CheckId = entity.CheckId,
            UserId = entity.UserId,
            FrequencyDays = entity.FrequencyDays,
            GracePeriodDays = entity.GracePeriodDays,
            LastPingAt = entity.LastPingAt,
            NextPingDue = entity.NextPingDue,
            GraceDeadline = graceDeadline,
            Status = entity.Status,
            MissedCount = entity.MissedCount,
            IsOverdue = !isPaused && now >= entity.NextPingDue,
            IsInGracePeriod = string.Equals(entity.Status, "GracePeriod", StringComparison.OrdinalIgnoreCase)
                              || (!isPaused && now >= entity.NextPingDue && now < graceDeadline),
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt
        };
    }
}
