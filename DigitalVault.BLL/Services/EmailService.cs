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

    public async Task SendOtpEmailAsync(string toEmail, string toName, string otpCode, int handoverId, CancellationToken cancellationToken = default)
    {
        var smtpHost = _configuration["Smtp:Host"];
        if (string.IsNullOrWhiteSpace(smtpHost))
        {
            var env = _configuration["ASPNETCORE_ENVIRONMENT"]
                ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
            if (string.Equals(env, "Development", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogInformation(
                    "[DEV OTP] Beneficiary {Email} requested OTP for HandoverId {HandoverId}. OTP: {OtpCode}",
                    toEmail,
                    handoverId,
                    otpCode);
            }
            else
            {
                _logger.LogWarning("SMTP is not configured; OTP email for HandoverId {HandoverId} was not dispatched.", handoverId);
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
            Subject = $"DigitalVault - OTP xác minh nhận bàn giao di sản (#{handoverId})",
            Body = $"Xin chào {toName},\n\nMã OTP xác minh của bạn cho hồ sơ bàn giao #{handoverId} là: {otpCode}\nMã có hiệu lực trong 5 phút. Tuyệt đối không chia sẻ mã này cho bất kỳ ai."
        };

        await client.SendMailAsync(message, cancellationToken);
    }
}
