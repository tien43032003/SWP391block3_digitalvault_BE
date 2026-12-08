using DigitalVault.DAL.Context;
using DigitalVault.DAL.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalVault.DAL;

public static class DependencyInjection
{
    // Đăng ký DbContext và toàn bộ Repository của tầng DAL
    public static IServiceCollection AddDataAccess(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException(
                "Thiếu ConnectionStrings:DefaultConnection. Đặt bằng User Secrets hoặc biến môi trường.");

        services.AddDbContext<DigitalVaultDbContext>(options => options.UseSqlServer(connectionString));

        // Mỗi Repository mới: thêm một dòng AddScoped<IXxxRepository, XxxRepository>() ở đây
        services.AddScoped<IHealthRepository, HealthRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IVaultRepository, VaultRepository>();
        services.AddScoped<IDigitalAssetRepository, DigitalAssetRepository>();
        services.AddScoped<IBeneficiaryAssignmentRepository, BeneficiaryAssignmentRepository>();
        services.AddScoped<IAssetDocumentRepository, AssetDocumentRepository>();
        services.AddScoped<IHandoverRequestRepository, HandoverRequestRepository>();
        services.AddScoped<ILegalVerificationRepository, LegalVerificationRepository>();
        services.AddScoped<IBeneficiaryHandoverRepository, BeneficiaryHandoverRepository>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<IAuditLogRepository, AuditLogRepository>();
        services.AddScoped<IAssetTypeRepository, AssetTypeRepository>();
        services.AddScoped<ISystemConfigRepository, SystemConfigRepository>();
        services.AddScoped<IAssetCoOwnerRepository, AssetCoOwnerRepository>();

        return services;
    }
}
