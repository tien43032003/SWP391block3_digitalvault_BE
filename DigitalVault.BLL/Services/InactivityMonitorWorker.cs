using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DigitalVault.BLL.Services;

public class InactivityMonitorWorker : BackgroundService
{
    private static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMinutes(5);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<InactivityMonitorWorker> _logger;
    private readonly TimeSpan _pollInterval;

    public InactivityMonitorWorker(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<InactivityMonitorWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        var configuredSeconds = int.TryParse(configuration["CheckIn:PollIntervalSeconds"], out var seconds) ? seconds : 0;
        _pollInterval = configuredSeconds >= 10
            ? TimeSpan.FromSeconds(configuredSeconds)
            : DefaultPollInterval;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_pollInterval);

        await RunScanSafelyAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunScanSafelyAsync(stoppingToken);
        }
    }

    private async Task RunScanSafelyAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var autoHandoverService = scope.ServiceProvider.GetRequiredService<IAutoHandoverService>();
            var processed = await autoHandoverService.ProcessInactivitySchedulesAsync(cancellationToken);
            if (processed > 0)
            {
                _logger.LogInformation("InactivityMonitorWorker processed {ProcessedCount} check-in schedule transition(s).", processed);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Graceful shutdown
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "InactivityMonitorWorker encountered an unhandled error while scanning check-in schedules.");
        }
    }
}
