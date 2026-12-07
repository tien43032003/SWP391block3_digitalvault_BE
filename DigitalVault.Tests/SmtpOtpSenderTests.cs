using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Security;
using Microsoft.Extensions.Logging;

// Khi SMTP lỗi, BE vẫn trả câu chung cho client nhưng phải ghi nguyên nhân thật vào log (không kèm mật khẩu)
static class SmtpOtpSenderTests
{
    private sealed class CapturingLogger : ILogger<SmtpOtpSender>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception) + (exception is null ? "" : " | " + exception)));
    }

    public static async Task Run(Action<bool, string> check)
    {
        const string secret = "super-secret-smtp-key";
        var logger = new CapturingLogger();
        var sender = new SmtpOtpSender(
            new MailOptions { Host = "localhost", Port = 1, Username = "login@smtp.test", Password = secret, From = "sender@example.test" },
            logger);

        var status = 0;
        try { await sender.SendEmail("someone@example.test", "subject", "body", default); }
        catch (WorkflowException ex) { status = ex.StatusCode; }

        check(status == 503, "smtp failure still returns a generic 503 to the caller");
        var entry = logger.Entries.SingleOrDefault(e => e.Level == LogLevel.Error);
        check(entry.Message is not null, "smtp failure is written to the log as an error");
        check(entry.Message is not null && entry.Message.Contains("localhost:1"), "smtp failure log names the host and port that failed");
        check(entry.Message is not null && entry.Message.Contains("SmtpException"), "smtp failure log names the exception type");
        check(logger.Entries.All(e => !e.Message.Contains(secret) && !e.Message.Contains("login@smtp.test") && !e.Message.Contains("someone@example.test")),
            "smtp failure log never contains the password, the login or the recipient");

        var notConfigured = 0;
        try { await new SmtpOtpSender(new MailOptions(), logger).SendEmail("a@b.test", "s", "b", default); }
        catch (WorkflowException ex) { notConfigured = ex.StatusCode; }
        check(notConfigured == 503, "missing mail configuration is rejected with 503");
    }
}
