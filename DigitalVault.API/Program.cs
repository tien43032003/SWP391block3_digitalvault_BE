using DigitalVault.API.Authentication;
using DigitalVault.API.Hubs;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Interfaces;
using DigitalVault.BLL.Security;
using DigitalVault.BLL.Services;
using DigitalVault.DAL.Context;
using DigitalVault.DAL.Repositories;
using DigitalVault.DAL.Storage;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using System.Threading.RateLimiting;
using DigitalVault.API.Authentication;
using DigitalVault.API.Hubs; // Khai báo này để nhận diện ChatHub



var builder = WebApplication.CreateBuilder(args);
// 1. Đăng ký SignalR Service
builder.Services.AddSignalR();
builder.Services.AddScoped<ChatService>();
// ... (các middleware khác)
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddScoped<AdminService>();

// 1. Đăng ký các Services Bảo mật & JWT
builder.Services.AddSingleton<IAccountEncryptionService, AccountEncryptionService>();

// 2. Cấu hình Swagger UI hỗ trợ nút "Authorize" (Bearer Token)
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "DigitalVault API",
        Version = "v1",
        Description = "Login returns a Bearer accessToken, or 202 with a mandatory 2FA challenge. Use Authorize with the JWT. Google uses temporary browser cookies only until OTP completes."
    });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Nhập accessToken; Swagger tự thêm tiền tố Bearer."
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });

    options.OperationFilter<DigitalVault.API.Swagger.MutationHeaderFilter>();
});

var cookieKeys = builder.Services.AddDataProtection()
    .SetApplicationName("DigitalVault")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "auth-keys")));

if (OperatingSystem.IsWindows())
{
    cookieKeys.ProtectKeysWithDpapi();
}

// 3. Đăng ký Repositories & Business Services
builder.Services.AddScoped<IVaultRepository, VaultRepository>();
builder.Services.AddScoped<ISigningKeyRepository, SigningKeyRepository>();
builder.Services.AddScoped<SigningKeyService>();
builder.Services.AddScoped<ISystemSettingsService, SystemSettingsService>();
builder.Services.AddScoped<VaultService>();
builder.Services.AddScoped<IWorkflowRepository, WorkflowRepository>();
builder.Services.AddScoped<ManagementService>();
builder.Services.AddHostedService<DigitalVault.API.Services.DeadManSwitchBackgroundService>();
builder.Services.AddScoped<IBeneficiaryService, BeneficiaryService>();
builder.Services.AddScoped<IdentityService>();
builder.Services.AddScoped<OwnerAccountService>();
builder.Services.AddScoped<IPaymentRepository, PaymentRepository>();
builder.Services.AddScoped<VnPayService>();
builder.Services.AddScoped<DigitalVault.API.Filters.RequireActiveSubscriptionFilter>();
builder.Services.AddSingleton(builder.Configuration.GetSection("VnPay").Get<VnPayOptions>() ?? new VnPayOptions());
builder.Services.AddScoped<SubscriptionQuotaService>();
builder.Services.AddSingleton(builder.Configuration.GetSection("SubscriptionQuota").Get<SubscriptionQuotaOptions>() ?? new SubscriptionQuotaOptions());
builder.Services.AddSingleton(builder.Configuration.GetSection("Security").Get<SecurityOptions>() ?? new SecurityOptions());

var mailOptions = new MailOptions();
builder.Configuration.GetSection("Mail").Bind(mailOptions);
builder.Configuration.GetSection("MailOptions").Bind(mailOptions);
if (string.IsNullOrWhiteSpace(mailOptions.Host)) mailOptions.Host = builder.Configuration["Mail:Host"] ?? "";
if (string.IsNullOrWhiteSpace(mailOptions.Username)) mailOptions.Username = builder.Configuration["Mail:Username"] ?? "";
if (string.IsNullOrWhiteSpace(mailOptions.Password)) mailOptions.Password = builder.Configuration["Mail:Password"] ?? "";
if (string.IsNullOrWhiteSpace(mailOptions.From)) mailOptions.From = builder.Configuration["Mail:From"] ?? "";

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
        | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto
        | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedHost;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddSingleton(mailOptions);
builder.Services.AddSingleton<DocumentProtection>();
builder.Services.AddSingleton<IOtpSender, SmtpOtpSender>(); // Đăng ký 1 lần duy nhất
builder.Services.AddSingleton<OtpService>();
// Tài liệu (đã mã hoá) lưu trong PostgreSQL vì ổ đĩa của máy chủ như Render bị xoá khi khởi động lại
builder.Services.AddSingleton<IDocumentStore>(sp => new DbDocumentStore(sp.GetRequiredService<IServiceScopeFactory>()));
builder.Services.AddVaultJwt(builder.Configuration);

builder.Services.AddAuthentication().AddCookie("GoogleTemporary", options =>
{
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
});

builder.Services.AddAuthorization();
builder.Services.AddGoogleEmailAuthentication(builder.Configuration);
builder.Services.AddVaultCors(builder.Configuration);

// 4. Rate Limiter Configuration
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    foreach (var policy in new[] { "login", "otp" })
    {
        options.AddPolicy(policy, ctx => RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    }
});

// 5. Database Context Configuration
builder.Services.AddDbContext<DigitalVaultDbContext>(options =>
{
    var connectionString = builder.Configuration.GetConnectionString("DigitalVault");
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new WorkflowException(503, "Missing ConnectionStrings:DigitalVault. Configure User Secrets or ConnectionStrings__DigitalVault.");
    }
    options.UseNpgsql(connectionString);
});

// Rào chắn kiểm tra Secret Key trước khi Build App
var encKey = builder.Configuration["Security:EncryptionKey"];
var jwtKey = builder.Configuration["Jwt:SigningKey"];

if (string.IsNullOrWhiteSpace(encKey) || System.Text.Encoding.UTF8.GetBytes(encKey).Length < 32)
{
    throw new InvalidOperationException("CRITICAL: Cấu hình 'Security:EncryptionKey' phải có độ dài tối thiểu 32 bytes (256-bit).");
}

if (string.IsNullOrWhiteSpace(jwtKey) || System.Text.Encoding.UTF8.GetBytes(jwtKey).Length < 32)
{
    throw new InvalidOperationException("CRITICAL: Cấu hình 'Jwt:SigningKey' phải có độ dài tối thiểu 32 bytes.");
}

// Build App
var app = builder.Build();

// 6. Tự động Migration & Seed Data khi ứng dụng khởi động
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<DigitalVaultDbContext>();
    await db.Database.EnsureCreatedAsync(); // Hoặc MigrateAsync() tùy dự án
    await DbInitializer.SeedAsync(db, builder.Configuration["Admin:BootstrapPassword"]);
}

app.UseForwardedHeaders();
app.UseVaultErrors();
app.UseHttpsRedirection();
app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "DigitalVault API v1");
    options.UseRequestInterceptor("(request) => { request.headers['X-Vault-Request'] = '1'; request.credentials = 'include'; return request; }");
});

app.UseRouting();
app.UseCors("Frontend");
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();



// 2. Map Hub Endpoint
app.MapControllers();
app.MapHub<ChatHub>("/hubs/chat"); // Đường dẫn Hub cho Frontend kết nối

app.Run();
