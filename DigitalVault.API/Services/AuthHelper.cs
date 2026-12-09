using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace DigitalVault.API.Services;

public static class AuthHelper
{
    public static int GetUserId(HttpContext httpContext)
    {
        var userIdClaim = httpContext.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? httpContext.User?.FindFirst("sub")?.Value;

        if (string.IsNullOrEmpty(userIdClaim))
        {
            throw new UnauthorizedAccessException("User ID not found in token");
        }

        if (int.TryParse(userIdClaim, out var userId))
        {
            return userId;
        }

        throw new UnauthorizedAccessException("Invalid user ID format in token");
    }

    public static string? GetUserEmail(HttpContext httpContext)
    {
        return httpContext.User?.FindFirst(ClaimTypes.Email)?.Value;
    }

    public static bool IsAuthenticated(HttpContext httpContext)
    {
        return httpContext.User?.Identity?.IsAuthenticated ?? false;
    }
}