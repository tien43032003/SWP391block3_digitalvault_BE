# SWP391 Block 3 - Digital Vault (Backend)

Backend của dự án Digital Vault, xây dựng bằng ASP.NET Core (.NET 8), EF Core và SQL Server.

- Repo frontend: https://github.com/tien43032003/SWP391block3_digitalvault_FE

## Kiến trúc 3 layer

```
DigitalVault.API   → Controllers, Program.cs (Swagger, CORS, Serilog)
DigitalVault.BLL   → Services (interface + impl), DTOs
DigitalVault.DAL   → Entities, DbContext, Repositories (interface + impl)
```

Luồng phụ thuộc: `API → BLL → DAL`.

- **Controller** mỏng: nhận request, gọi Service, trả response. Không chứa logic nghiệp vụ, không gọi `DbContext`.
- **Service** chứa logic nghiệp vụ, làm việc với DTO. Không trả Entity ra ngoài API.
- **Repository** chỉ truy cập dữ liệu.
- Mọi Service/Repository đều có interface và được đăng ký qua DI.

## Yêu cầu

- .NET SDK 8 trở lên
- SQL Server (LocalDB, Express hoặc bản đầy đủ)
- Công cụ EF: `dotnet tool install --global dotnet-ef`

## Cài đặt và chạy

1. Tạo database `DigitalVaultDB` bằng file `DigitalVault_Script.sql` (do lead cung cấp).
1b. Chạy thêm `database/auth_schema_update.sql` (cột `USERS.IdentityNumber` và bảng `REFRESH_TOKENS` cho chức năng Auth).
2. Đặt connection string bằng User Secrets (không commit lên Git):

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost;Database=DigitalVaultDB;Trusted_Connection=True;TrustServerCertificate=True;" --project DigitalVault.API
```

Đổi `Server=` cho đúng instance SQL Server trên máy bạn. Nếu dùng SQL login, thêm `User Id=...;Password=...;` ngay trong lệnh trên, tuyệt đối không ghi vào `appsettings.json`.

3. Chạy API:

```powershell
dotnet run --project DigitalVault.API --launch-profile http
```

- Swagger: http://localhost:5140/swagger
- Kiểm tra kết nối DB: `GET http://localhost:5140/api/health`

## Cấu hình

| Khoá | Mô tả |
| --- | --- |
| `ConnectionStrings:DefaultConnection` | Chuỗi kết nối SQL Server (đặt bằng User Secrets) |
| `Cors:AllowedOrigins` | Danh sách origin FE được phép gọi API (mặc định `http://localhost:53499`) |
| `Jwt:SigningKey` | Khoá ký JWT, tối thiểu 32 ký tự (đặt bằng User Secrets). `Jwt:Issuer`, `Jwt:Audience`, `Jwt:LifetimeMinutes` có sẵn trong `appsettings.json` |
| `Mail:Host`, `Mail:Port`, `Mail:Username`, `Mail:Password`, `Mail:From` | SMTP gửi OTP đăng ký / 2FA Email / Google (đặt bằng User Secrets) |
| `Google:ClientId`, `Google:ClientSecret`, `Google:FrontendCallbackUrl` | Đăng nhập Google OIDC + OTP; để trống thì chỉ đăng nhập bằng mật khẩu |
| `Serilog` | Cấu hình logging |

Không log và không trả về mật khẩu hay token.

## Thêm một chức năng mới

Ví dụ thêm `Foo`:

1. **DAL**: tạo `Repositories/IFooRepository.cs` và `FooRepository.cs`. Thêm một dòng `services.AddScoped<IFooRepository, FooRepository>();` vào `DigitalVault.DAL/DependencyInjection.cs`.
2. **BLL**: tạo DTO trong `DTOs/`, rồi `Services/IFooService.cs` và `FooService.cs`. Thêm một dòng `services.AddScoped<IFooService, FooService>();` vào `DigitalVault.BLL/DependencyInjection.cs`.
3. **API**: tạo `Controllers/FoosController.cs`, route kebab-case, danh từ số nhiều (`/api/foos`).

Tham khảo mẫu có sẵn: `HealthController` → `HealthService` → `HealthRepository`.

## Entity và database

Entity và `DigitalVaultDbContext` được scaffold từ database có sẵn, nằm trong `DigitalVault.DAL`. Entity `DigitalVault` được đổi tên thành `Vault` (map vào bảng `DIGITAL_VAULTS`) vì trùng tên với namespace gốc.

Nếu schema database thay đổi, scaffold lại:

```powershell
dotnet ef dbcontext scaffold "Name=ConnectionStrings:DefaultConnection" Microsoft.EntityFrameworkCore.SqlServer --project DigitalVault.DAL --startup-project DigitalVault.API --output-dir Entities --context-dir Context --context DigitalVaultDbContext --no-onconfiguring --force
```

Lưu ý: lệnh trên ghi đè Entity và DbContext, và sẽ tạo lại class `DigitalVault` nên phải đổi tên thành `Vault` lần nữa. Hỏi lead trước khi đổi schema.

## Quy tắc làm việc nhóm

- Không push trực tiếp lên nhánh `main`.
- Mỗi người làm trên nhánh riêng, ví dụ `feature/auth` hoặc `fix/vault-bug`.
- Commit theo Conventional Commits (`feat:`, `fix:`, `refactor:`, `test:`, `docs:`, `chore:`).
- Mở Pull Request để nhóm review trước khi merge vào `main`.
