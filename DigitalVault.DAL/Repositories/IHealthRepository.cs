namespace DigitalVault.DAL.Repositories;

public interface IHealthRepository
{
    // Kiểm tra có kết nối được tới database hay không
    Task<bool> CanConnectAsync(CancellationToken cancellationToken = default);
}
