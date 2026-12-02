using System.Security.Claims;
using DigitalVault.BLL.Interfaces;

namespace DigitalVault.API.Services;

public class CurrentUserService : ICurrentUserService
{
    private const string UserIdHeaderName = "X-User-Id";
    private readonly IHttpContextAccessor _httpContextAccessor;

    public CurrentUserService(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public int? UserId
    {
        get
        {
            var httpContext = _httpContextAccessor.HttpContext;
            if (httpContext == null)
            {
                return null;
            }

            if (httpContext.User.Identity?.IsAuthenticated == true)
            {
                var claimValue = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                    ?? httpContext.User.FindFirstValue("userId")
                    ?? httpContext.User.FindFirstValue("sub");

                if (int.TryParse(claimValue, out var claimUserId))
                {
                    return claimUserId;
                }
            }

            if (httpContext.Request.Headers.TryGetValue(UserIdHeaderName, out var headerValues)
                && int.TryParse(headerValues.FirstOrDefault(), out var headerUserId))
            {
                return headerUserId;
            }

            return null;
        }
    }

    public string? IpAddress
        => _httpContextAccessor.HttpContext?.Connection?.RemoteIpAddress?.ToString();
}
