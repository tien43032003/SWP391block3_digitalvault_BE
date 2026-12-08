using DigitalVault.DAL.Entities;

namespace DigitalVault.DAL.Repositories;

public interface ISystemConfigRepository
{
    Task<IReadOnlyList<SystemConfig>> GetAllAsync(string? category, CancellationToken cancellationToken = default);
    Task<SystemConfig?> GetByKeyAsync(string configKey, CancellationToken cancellationToken = default);
    Task UpsertAsync(SystemConfig config, CancellationToken cancellationToken = default);
    Task<long> GetLongValueAsync(string configKey, long defaultValue, CancellationToken cancellationToken = default);
    Task<int> GetIntValueAsync(string configKey, int defaultValue, CancellationToken cancellationToken = default);
    Task<string> GetStringValueAsync(string configKey, string defaultValue, CancellationToken cancellationToken = default);
}
