using DigitalVault.BLL.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalVault.BLL;

public static class DependencyInjection
{
    // Đăng ký toàn bộ Service của tầng BLL
    public static IServiceCollection AddBusinessLogic(this IServiceCollection services)
    {
        // Mỗi Service mới: thêm một dòng AddScoped<IXxxService, XxxService>() ở đây
        services.AddScoped<IHealthService, HealthService>();

        return services;
    }
}
