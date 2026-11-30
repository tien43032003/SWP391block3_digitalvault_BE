using DigitalVault.BLL.DTOs;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.BLL.Services;

public class HealthService : IHealthService
{
    private readonly IHealthRepository _healthRepository;

    public HealthService(IHealthRepository healthRepository)
    {
        _healthRepository = healthRepository;
    }

    public async Task<HealthResponseDto> CheckAsync(CancellationToken cancellationToken = default)
    {
        var connected = await _healthRepository.CanConnectAsync(cancellationToken);
        return new HealthResponseDto
        {
            Status = connected ? "Healthy" : "Unhealthy",
            DatabaseConnected = connected,
            CheckedAt = DateTime.UtcNow
        };
    }
}
