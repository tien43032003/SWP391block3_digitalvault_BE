using DigitalVault.API.Middleware;
using DigitalVault.API.Services;
using DigitalVault.API.Swagger;
using DigitalVault.BLL;
using DigitalVault.BLL.Interfaces;
using DigitalVault.DAL;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Serilog: cấu hình đọc từ appsettings (section "Serilog"), không log mật khẩu/token
builder.Host.UseSerilog((context, services, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services));

// Đăng ký DI cho từng layer
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddDataAccess(builder.Configuration);
builder.Services.AddBusinessLogic();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.OperationFilter<AddUserIdHeaderOperationFilter>();
});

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

app.UseMiddleware<ExceptionHandlingMiddleware>();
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
