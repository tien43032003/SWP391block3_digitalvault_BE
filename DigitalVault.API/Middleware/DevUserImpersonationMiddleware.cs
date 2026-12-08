using System.Security.Claims;
using DigitalVault.DAL.Repositories;

namespace DigitalVault.API.Middleware;

/// <summary>
/// Middleware chỉ chạy trong môi trường Development khi chưa tích hợp nhánh Auth/JWT của nhóm.
/// Đọc header X-Dev-User-Id và nạp Claims thật từ database để giả lập phiên đăng nhập.
/// </summary>
public class DevUserImpersonationMiddleware
{
    public const string HeaderName = "X-Dev-User-Id";
    private readonly RequestDelegate _next;

    public DevUserImpersonationMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, IUserRepository userRepository)
    {
        if (context.User.Identity?.IsAuthenticated != true
            && context.Request.Headers.TryGetValue(HeaderName, out var rawUserId)
            && int.TryParse(rawUserId.FirstOrDefault(), out var userId))
        {
            var user = await userRepository.GetByIdWithRolesAsync(userId, context.RequestAborted);
            if (user is not null && string.Equals(user.Status, "Active", StringComparison.OrdinalIgnoreCase))
            {
                var claims = new List<Claim>
                {
                    new(ClaimTypes.NameIdentifier, user.UserId.ToString()),
                    new(ClaimTypes.Email, user.Email),
                    new(ClaimTypes.Name, user.FullName)
                };

                foreach (var role in user.Roles)
                {
                    claims.Add(new Claim(ClaimTypes.Role, role.RoleName));
                }

                var identity = new ClaimsIdentity(claims, "DevHeader");
                context.User = new ClaimsPrincipal(identity);
            }
        }

        await _next(context);
    }
}
