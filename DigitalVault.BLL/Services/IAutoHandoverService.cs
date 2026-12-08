namespace DigitalVault.BLL.Services;

public interface IAutoHandoverService
{
    Task<int> ProcessInactivitySchedulesAsync(CancellationToken cancellationToken = default);
}
