using DigitalVault.BLL.Interfaces;
using DigitalVault.BLL.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalVault.BLL;

public static class DependencyInjection
{
    // Đăng ký toàn bộ Service của tầng BLL
    public static IServiceCollection AddBusinessLogic(this IServiceCollection services)
    {
        // Hạ tầng dùng chung trong BLL
        services.AddScoped<IOwnerContextService, OwnerContextService>();
        services.AddSingleton<IEncryptionService, AesEncryptionService>();
        services.AddSingleton<IFileStorageService, LocalFileStorageService>();

        // Mỗi Service mới: thêm một dòng AddScoped<IXxxService, XxxService>() ở đây
        services.AddScoped<IHealthService, HealthService>();
        services.AddScoped<IVaultService, VaultService>();
        services.AddScoped<IDigitalAssetService, DigitalAssetService>();
        services.AddScoped<IBeneficiaryAssignmentService, BeneficiaryAssignmentService>();
        services.AddScoped<IAssetDocumentService, AssetDocumentService>();
        services.AddScoped<IHandoverRequestService, HandoverRequestService>();

        return services;
    }
}
