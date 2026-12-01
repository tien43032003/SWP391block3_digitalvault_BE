namespace DigitalVault.BLL.Services;

public interface ICurrentUserService
{
    int? UserId { get; }
    string? Email { get; }
    IReadOnlyCollection<string> Roles { get; }
    string? IpAddress { get; }
    bool IsInRole(string roleName);
    int RequireUserId();
    int RequireRole(string roleName);
}
