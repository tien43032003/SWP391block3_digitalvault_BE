namespace DigitalVault.BLL.Services;

public interface IEmailService
{
    Task SendOtpEmailAsync(string toEmail, string toName, string otpCode, int handoverId, CancellationToken cancellationToken = default);
}
