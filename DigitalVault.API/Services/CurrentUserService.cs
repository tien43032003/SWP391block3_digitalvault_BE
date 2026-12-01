using System.Security.Claims;
using DigitalVault.BLL.Exceptions;
using DigitalVault.BLL.Services;

namespace DigitalVault.API.Services;

public class CurrentUserService : ICurrentUserService
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public CurrentUserService(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public int? UserId
    {
        get
        {
            var user = _httpContextAccessor.HttpContext?.User;
            var raw = user?.FindFirstValue(ClaimTypes.NameIdentifier) ?? user?.FindFirstValue("sub");
            return int.TryParse(raw, out var id) ? id : null;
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
