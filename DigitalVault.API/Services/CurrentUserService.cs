using System.Security.Claims;
using DigitalVault.BLL.Exceptions;

namespace DigitalVault.API.Services;

public class CurrentUserService : DigitalVault.BLL.Services.ICurrentUserService, DigitalVault.BLL.Interfaces.ICurrentUserService
{
    private const string LegacyUserIdHeaderName = "X-User-Id";
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IHostEnvironment _environment;

    public CurrentUserService(IHttpContextAccessor httpContextAccessor, IHostEnvironment environment)
    {
        _httpContextAccessor = httpContextAccessor;
        _environment = environment;
    }

    public int? UserId
    {
        get
        {
            var httpContext = _httpContextAccessor.HttpContext;
            if (httpContext is null)
            {
                return null;
            }

            if (httpContext.User.Identity?.IsAuthenticated == true)
            {
                var raw = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                    ?? httpContext.User.FindFirstValue("sub")
                    ?? httpContext.User.FindFirstValue("userId");

                if (int.TryParse(raw, out var claimUserId))
                {
                    return claimUserId;
                }
            }

            if (_environment.IsDevelopment()
                && httpContext.Request.Headers.TryGetValue(LegacyUserIdHeaderName, out var headerValues)
                && int.TryParse(headerValues.FirstOrDefault(), out var headerUserId))
            {
                return headerUserId;
            }

            return null;
        }
    }

    public string? Email
    {
        get
        {
            var user = _httpContextAccessor.HttpContext?.User;
            return user?.FindFirstValue(ClaimTypes.Email) ?? user?.FindFirstValue("email");
        }
    }

    public IReadOnlyCollection<string> Roles
    {
        get
        {
            var user = _httpContextAccessor.HttpContext?.User;
            if (user is null)
            {
                return [];
            }

            return user.Claims
                .Where(c => c.Type == ClaimTypes.Role || c.Type == "role")
                .Select(c => c.Value)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public string? IpAddress
        => _httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public bool IsInRole(string roleName)
        => Roles.Any(r => string.Equals(r, roleName, StringComparison.OrdinalIgnoreCase));

    public int RequireUserId()
        => UserId ?? throw new UnauthorizedException("Authentication is required.");

    public int RequireRole(string roleName)
    {
        var userId = RequireUserId();
        if (!IsInRole(roleName))
        {
            throw new ForbiddenException($"Role '{roleName}' is required to perform this action.");
        }
        return userId;
    }
}
