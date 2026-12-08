using DigitalVault.API.Authentication;
using DigitalVault.API.Middleware;
using DigitalVault.API.Services;
using DigitalVault.BLL;
using DigitalVault.BLL.Security;
using DigitalVault.DAL;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.OpenApi.Models;
using Serilog;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Serilog: cấu hình đọc từ appsettings (section "Serilog"), không log mật khẩu/token
builder.Host.UseSerilog((context, services, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services));

// Đăng ký DI cho từng layer
builder.Services.AddDataAccess(builder.Configuration);
builder.Services.AddBusinessLogic();
builder.Services.AddMemoryCache();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<DigitalVault.BLL.Services.ICurrentUserService, CurrentUserService>();
builder.Services.AddScoped<DigitalVault.BLL.Interfaces.ICurrentUserService, CurrentUserService>();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();

// Swagger có nút Authorize (Bearer JWT + DevUserId khi Development)
static string FormatSwaggerSchemaId(Type type)
{
    if (!type.IsGenericType)
        return (type.FullName ?? type.Name).Replace("+", ".");

    var baseName = type.GetGenericTypeDefinition().FullName ?? type.Name;
    var backtick = baseName.IndexOf('`');
    if (backtick >= 0) baseName = baseName[..backtick];
    var args = string.Join("_", type.GetGenericArguments().Select(FormatSwaggerSchemaId));
    return $"{baseName.Replace("+", ".")}Of{args}";
}

builder.Services.AddSwaggerGen(options =>
{
    options.CustomSchemaIds(FormatSwaggerSchemaId);

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Nhập accessToken; Swagger tự thêm tiền tố Bearer."
    });

    options.AddSecurityDefinition("DevUserId", new OpenApiSecurityScheme
    {
        Description = "Development only: Enter UserId to impersonate (e.g. Owner/Executor/Verifier/Beneficiary/Admin)",
        Name = DevUserImpersonationMiddleware.HeaderName,
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            Array.Empty<string>()
        },
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "DevUserId" }
            },
            Array.Empty<string>()
        }
    });
});

// Data Protection: khoá mã hoá cookie tạm của luồng Google OIDC (App_Data không commit lên Git)
var cookieKeys = builder.Services.AddDataProtection()
    .SetApplicationName("DigitalVault")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "auth-keys")));
if (OperatingSystem.IsWindows())
{
    cookieKeys.ProtectKeysWithDpapi();
}

// Gửi OTP qua email (cấu hình section "Mail", đặt bằng User Secrets)
var mailOptions = builder.Configuration.GetSection("Mail").Get<MailOptions>() ?? new MailOptions();
builder.Services.AddSingleton(mailOptions);
builder.Services.AddSingleton<IOtpSender, SmtpOtpSender>();

// Xác thực: JWT Bearer, Google OIDC (+ OTP), cookie tạm cho Google
builder.Services.AddVaultJwt(builder.Configuration);
builder.Services.AddAuthentication().AddCookie("GoogleTemporary", options =>
{
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
});
builder.Services.AddAuthorization();
builder.Services.AddGoogleEmailAuthentication(builder.Configuration);

// CORS: chỉ cho phép các origin khai báo trong Cors:AllowedOrigins (mặc định là FE dev)
const string FrontendCorsPolicy = "Frontend";
builder.Services.AddVaultCors(builder.Configuration);

// Giới hạn tần suất cho login/OTP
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

var app = builder.Build();

app.UseSerilogRequestLogging();
app.UseVaultErrors();
app.UseMiddleware<ExceptionHandlingMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        // Luồng Google dùng cookie nên Swagger phải gửi kèm header này
        options.UseRequestInterceptor("(request) => { request.headers['X-Vault-Request'] = '1'; request.credentials = 'include'; return request; }");
    });
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseCors(FrontendCorsPolicy);
app.UseAuthentication();
if (app.Environment.IsDevelopment())
{
    app.UseMiddleware<DevUserImpersonationMiddleware>();
}
app.UseAuthorization();
app.UseRateLimiter();
app.MapControllers();

app.Run();
