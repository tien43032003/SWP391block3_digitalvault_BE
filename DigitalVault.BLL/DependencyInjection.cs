using DigitalVault.BLL.Interfaces;
using DigitalVault.BLL.Security;
using DigitalVault.BLL.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalVault.BLL;

public static class DependencyInjection
{
    // Đăng ký toàn bộ Service của tầng BLL
    public static IServiceCollection AddBusinessLogic(this IServiceCollection services)
    {
        // Hạ tầng dùng chung trong BLL (Owner Vault & Handover)
        services.AddScoped<IOwnerContextService, OwnerContextService>();
        services.AddSingleton<IEncryptionService, AesEncryptionService>();
        services.AddSingleton<DigitalVault.BLL.Interfaces.IFileStorageService, LocalFileStorageService>();

        // Core & Auth
        services.AddScoped<IHealthService, HealthService>();
        services.AddScoped<IdentityService>();
        services.AddSingleton<OtpService>();

        // Owner Vault & Handover Draft
        services.AddScoped<IVaultService, VaultService>();
        services.AddScoped<IDigitalAssetService, DigitalAssetService>();
        services.AddScoped<IBeneficiaryAssignmentService, BeneficiaryAssignmentService>();
        services.AddScoped<IAssetDocumentService, AssetDocumentService>();
        services.AddScoped<IHandoverRequestService, HandoverRequestService>();
        services.AddScoped<IAssetTypeService, AssetTypeService>();
        services.AddScoped<ISystemConfigService, SystemConfigService>();
        services.AddScoped<IAssetCoOwnerService, AssetCoOwnerService>();

        // Executor, Verifier, Beneficiary, Notifications & Audit
        services.AddSingleton<DigitalVault.BLL.Services.IFileStorageService, FileStorageService>();
        services.AddScoped<IEmailService, EmailService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IAuditLogService, AuditLogService>();
        services.AddScoped<IExecutorHandoverService, ExecutorHandoverService>();
        services.AddScoped<ILegalVerificationService, LegalVerificationService>();
        services.AddScoped<IBeneficiaryHandoverService, BeneficiaryHandoverService>();

        return services;
    }
}
