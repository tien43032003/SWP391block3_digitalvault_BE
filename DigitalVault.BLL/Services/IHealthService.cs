using DigitalVault.BLL.DTOs;

namespace DigitalVault.BLL.Services;

public interface IHealthService
{
    Task<HealthResponseDto> CheckAsync(CancellationToken cancellationToken = default);
}
