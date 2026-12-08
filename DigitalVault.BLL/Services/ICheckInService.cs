using DigitalVault.BLL.DTOs;

namespace DigitalVault.BLL.Services;

public interface ICheckInService
{
    Task<CheckInStatusDto> GetMyStatusAsync(CancellationToken cancellationToken = default);
    Task<CheckInPingResponseDto> PingAsync(CancellationToken cancellationToken = default);
    Task<CheckInStatusDto> UpdateConfigAsync(UpdateCheckInConfigDto dto, CancellationToken cancellationToken = default);
    Task<CheckInStatusDto> PauseAsync(CancellationToken cancellationToken = default);
    Task<CheckInStatusDto> ResumeAsync(CancellationToken cancellationToken = default);
}
