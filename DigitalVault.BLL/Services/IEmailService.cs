namespace DigitalVault.BLL.Services;

public interface IEmailService
{
    Task SendOtpEmailAsync(string toEmail, string toName, string otpCode, int handoverId, CancellationToken cancellationToken = default);
    Task SendCheckInReminderEmailAsync(string toEmail, string toName, DateTime nextPingDueUtc, DateTime graceDeadlineUtc, CancellationToken cancellationToken = default);
    Task SendAutoHandoverNotificationEmailAsync(string toEmail, string toName, string vaultName, int requestId, CancellationToken cancellationToken = default);
}
