using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace DigitalVault.BLL.Services;

public class EmailService : IEmailService
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<EmailService> _logger;

    public EmailService(
        IConfiguration configuration,
        ILogger<EmailService> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    public Task SendOtpEmailAsync(string toEmail, string toName, string otpCode, int handoverId, CancellationToken cancellationToken = default)
        => SendEmailAsync(
            toEmail,
            $"DigitalVault - OTP xác minh nhận bàn giao di sản (#{handoverId})",
            $"Xin chào {toName},\n\nMã OTP xác minh của bạn cho hồ sơ bàn giao #{handoverId} là: {otpCode}\nMã có hiệu lực trong 5 phút. Tuyệt đối không chia sẻ mã này cho bất kỳ ai.",
            $"[DEV OTP] Beneficiary {toEmail} requested OTP for HandoverId {handoverId}. OTP: {otpCode}",
            cancellationToken);

    public Task SendCheckInReminderEmailAsync(
        string toEmail,
        string toName,
        DateTime nextPingDueUtc,
        DateTime graceDeadlineUtc,
        CancellationToken cancellationToken = default)
        => SendEmailAsync(
            toEmail,
            "DigitalVault - Nhắc nhở check-in hoạt động",
            $"Xin chào {toName},\n\nBạn đã quá hạn check-in hoạt động (hạn: {nextPingDueUtc:yyyy-MM-dd HH:mm} UTC).\nVui lòng đăng nhập và thực hiện check-in trước {graceDeadlineUtc:yyyy-MM-dd HH:mm} UTC để tránh hệ thống tự động kích hoạt quy trình bàn giao tài sản.",
            $"[DEV CHECK-IN REMINDER] Owner {toEmail} entered GracePeriod (due: {nextPingDueUtc:O}, graceDeadline: {graceDeadlineUtc:O}).",
            cancellationToken);

    public Task SendAutoHandoverNotificationEmailAsync(
        string toEmail,
        string toName,
        string vaultName,
        int requestId,
        CancellationToken cancellationToken = default)
        => SendEmailAsync(
            toEmail,
            $"DigitalVault - Thông báo kích hoạt bàn giao tự động (#{requestId})",
            $"Xin chào {toName},\n\nHệ thống đã tự động khởi tạo hồ sơ bàn giao (#{requestId}) cho két \"{vaultName}\" do chủ sở hữu không check-in trong thời gian cấu hình.",
            $"[DEV AUTO-HANDOVER] Notification sent to {toEmail} for Vault '{vaultName}' RequestId {requestId}.",
            cancellationToken);

    private async Task SendEmailAsync(
        string toEmail,
        string subject,
        string body,
        string devLogMessage,
        CancellationToken cancellationToken)
    {
        var smtpHost = _configuration["Smtp:Host"];
        if (string.IsNullOrWhiteSpace(smtpHost))
        {
            var env = _configuration["ASPNETCORE_ENVIRONMENT"]
                ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
            if (string.Equals(env, "Development", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogInformation("{DevMessage}", devLogMessage);
            }
            else
            {
                _logger.LogWarning("SMTP is not configured; email '{Subject}' to {Email} was not dispatched.", subject, toEmail);
            }
            return;
        }

        var port = int.TryParse(_configuration["Smtp:Port"], out var parsedPort) ? parsedPort : 587;
        var enableSsl = !bool.TryParse(_configuration["Smtp:EnableSsl"], out var parsedSsl) || parsedSsl;
        var username = _configuration["Smtp:Username"];
        var password = _configuration["Smtp:Password"];
        var fromEmail = _configuration["Smtp:FromEmail"] ?? username ?? "noreply@digitalvault.local";

        using var client = new SmtpClient(smtpHost, port)
        {
            EnableSsl = enableSsl
        };

        if (!string.IsNullOrWhiteSpace(username))
        {
            client.Credentials = new NetworkCredential(username, password);
        }

        using var message = new MailMessage(fromEmail, toEmail)
        {
            Subject = subject,
            Body = body
        };

        await client.SendMailAsync(message, cancellationToken);
    }
}
