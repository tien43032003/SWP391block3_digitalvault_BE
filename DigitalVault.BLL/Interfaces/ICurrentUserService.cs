namespace DigitalVault.BLL.Interfaces;

public interface ICurrentUserService
{
    int? UserId { get; }
    string? IpAddress { get; }
}
