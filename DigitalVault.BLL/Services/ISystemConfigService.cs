using DigitalVault.BLL.DTOs;

namespace DigitalVault.BLL.Services;

public interface ISystemConfigService
{
    Task<IReadOnlyList<SystemConfigDto>> GetAllAsync(string? category, CancellationToken cancellationToken = default);
    Task<SystemConfigDto> GetByKeyAsync(string configKey, CancellationToken cancellationToken = default);
    Task<SystemConfigDto> UpsertAsync(string configKey, UpsertSystemConfigRequestDto dto, CancellationToken cancellationToken = default);
}
