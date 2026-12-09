using DigitalVault.BLL.Configuration;
using DigitalVault.BLL.Services;
using DigitalVault.DAL.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalVault.BLL;

public static class DependencyInjection
{
    // Đăng ký toàn bộ Service của tầng BLL
    public static IServiceCollection AddBusinessLogic(this IServiceCollection services, VnPayOptions vnPayOptions)
    {
        // Mỗi Service mới: thêm một dòng AddScoped<IXxxService, XxxService>() ở đây
        services.AddScoped<IHealthService, HealthService>();
        services.AddScoped<IVnPayService>(serviceProvider => new VnPayService(
            serviceProvider.GetRequiredService<IVnPayPaymentRepository>(),
            vnPayOptions));
        services.AddScoped<ISigningKeyService, SigningKeyService>();
        services.AddScoped<IDocumentService, DocumentService>();

        return services;
    }
}
