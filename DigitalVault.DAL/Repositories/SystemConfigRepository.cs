using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DigitalVault.DAL.Repositories;

public class SystemConfigRepository : ISystemConfigRepository
{
    private readonly DigitalVaultDbContext _context;

    public SystemConfigRepository(DigitalVaultDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<SystemConfig>> GetAllAsync(string? category, CancellationToken cancellationToken = default)
    {
        var query = _context.SystemConfigs
            .AsNoTracking()
            .Include(c => c.UpdatedByNavigation)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(category))
        {
            query = query.Where(c => c.Category == category);
        }

        return await query
            .OrderBy(c => c.Category)
            .ThenBy(c => c.ConfigKey)
            .ToListAsync(cancellationToken);
    }

    public Task<SystemConfig?> GetByKeyAsync(string configKey, CancellationToken cancellationToken = default)
        => _context.SystemConfigs
            .Include(c => c.UpdatedByNavigation)
            .FirstOrDefaultAsync(c => c.ConfigKey == configKey, cancellationToken);

    public async Task UpsertAsync(SystemConfig config, CancellationToken cancellationToken = default)
    {
        var existing = await _context.SystemConfigs.FirstOrDefaultAsync(c => c.ConfigKey == config.ConfigKey, cancellationToken);
        if (existing is null)
        {
            await _context.SystemConfigs.AddAsync(config, cancellationToken);
        }
        else
        {
            existing.ConfigValue = config.ConfigValue;
            existing.ValueType = config.ValueType;
            existing.Category = config.Category;
            existing.Description = config.Description;
            existing.UpdatedBy = config.UpdatedBy;
            existing.UpdatedAt = config.UpdatedAt;
        }

        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<long> GetLongValueAsync(string configKey, long defaultValue, CancellationToken cancellationToken = default)
    {
        var raw = await _context.SystemConfigs
            .AsNoTracking()
            .Where(c => c.ConfigKey == configKey)
            .Select(c => c.ConfigValue)
            .FirstOrDefaultAsync(cancellationToken);

        return long.TryParse(raw, out var value) ? value : defaultValue;
    }

    public async Task<int> GetIntValueAsync(string configKey, int defaultValue, CancellationToken cancellationToken = default)
    {
        var raw = await _context.SystemConfigs
            .AsNoTracking()
            .Where(c => c.ConfigKey == configKey)
            .Select(c => c.ConfigValue)
            .FirstOrDefaultAsync(cancellationToken);

        return int.TryParse(raw, out var value) ? value : defaultValue;
    }

    public async Task<string> GetStringValueAsync(string configKey, string defaultValue, CancellationToken cancellationToken = default)
    {
        var raw = await _context.SystemConfigs
            .AsNoTracking()
            .Where(c => c.ConfigKey == configKey)
            .Select(c => c.ConfigValue)
            .FirstOrDefaultAsync(cancellationToken);

        return string.IsNullOrWhiteSpace(raw) ? defaultValue : raw;
    }
}
