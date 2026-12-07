using DigitalVault.BLL;
using DigitalVault.BLL.Configuration;
using DigitalVault.DAL;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Serilog: cấu hình đọc từ appsettings (section "Serilog"), không log mật khẩu/token
builder.Host.UseSerilog((context, services, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services));

// Đăng ký DI cho từng layer
builder.Services.AddDataAccess(builder.Configuration);
builder.Services.AddBusinessLogic(
    builder.Configuration.GetSection(VnPayOptions.SectionName).Get<VnPayOptions>() ?? new VnPayOptions());

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// CORS: chỉ cho phép các origin khai báo trong Cors:AllowedOrigins (mặc định là FE dev)
const string FrontendCorsPolicy = "Frontend";
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
{
    options.AddPolicy(FrontendCorsPolicy, policy => policy
        .WithOrigins(allowedOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod());
});

var app = builder.Build();

app.UseSerilogRequestLogging();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseCors(FrontendCorsPolicy);
app.UseAuthorization();
app.MapControllers();

app.Run();
