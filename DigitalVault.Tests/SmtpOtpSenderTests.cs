using System.Net.Mail;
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

        var attachmentLogger = new CapturingLogger();
        var attachmentSender = new SmtpOtpSender(
            new MailOptions { Host = "localhost", Port = 1, Username = "login@smtp.test", Password = secret, From = "sender@example.test" },
            attachmentLogger);

        const string zipPassword = "ZipSecretPass987";
        var zipBytes = PasswordZipArchive.Create("Giấy chứng tử.pdf", "pdf-bytes"u8.ToArray(), zipPassword);

        var attachmentStatus = 0;
        try
        {
            await attachmentSender.SendEmailWithAttachment(
                "recipient@example.test",
                "DigitalVault - Giấy tờ được bảo vệ",
                $"Mật khẩu giải nén: {zipPassword}",
                new EmailAttachment("Giấy chứng tử.zip", "application/zip", zipBytes),
                default);
        }
        catch (WorkflowException ex) { attachmentStatus = ex.StatusCode; }

        check(attachmentStatus == 503, "smtp attachment failure returns 503 to the caller");
        var attachmentError = attachmentLogger.Entries.SingleOrDefault(e => e.Level == LogLevel.Error);
        check(attachmentError.Message is not null &&
            attachmentError.Message.Contains("localhost:1") &&
            attachmentError.Message.Contains("SmtpException"),
            "smtp attachment failure logs host, port, and exception type");
        check(attachmentLogger.Entries.All(e =>
                !e.Message.Contains(secret) &&
                !e.Message.Contains("login@smtp.test") &&
                !e.Message.Contains("recipient@example.test") &&
                !e.Message.Contains(zipPassword)),
            "smtp attachment failure log never leaks smtp password, username, recipient, or zip password");

        var normalizedStatus = 0;
        var asciiZipName = PasswordZipArchive.BuildZipFileName("Giấy chứng tử.pdf");
        try
        {
            await attachmentSender.SendEmailWithAttachment(
                "recipient@example.test",
                "DigitalVault - Giấy tờ được bảo vệ",
                $"Mật khẩu giải nén: {zipPassword}",
                new EmailAttachment(asciiZipName, "application/zip", zipBytes),
                default);
        }
        catch (WorkflowException ex) { normalizedStatus = ex.StatusCode; }
        check(normalizedStatus == 503 && asciiZipName == "Giay_chung_tu.zip",
            "smtp attachment failure with normalized Vietnamese zip filename also returns 503 safely");

        var unconfiguredAttachmentStatus = 0;
        try
        {
            await new SmtpOtpSender(new MailOptions(), attachmentLogger).SendEmailWithAttachment(
                "a@b.test",
                "s",
                "b",
                new EmailAttachment("doc.zip", "application/zip", zipBytes),
                default);
        }
        catch (WorkflowException ex) { unconfiguredAttachmentStatus = ex.StatusCode; }
        check(unconfiguredAttachmentStatus == 503, "missing mail configuration for attachment delivery is rejected with 503");

        var nullAttachmentRejected = false;
        try { await attachmentSender.SendEmailWithAttachment("a@b.test", "s", "b", null!, default); }
        catch (ArgumentNullException) { nullAttachmentRejected = true; }
        check(nullAttachmentRejected, "null attachment is rejected with ArgumentNullException");

        var nonZipStatus = 0;
        try
        {
            await attachmentSender.SendEmailWithAttachment(
                "recipient@example.test",
                "DigitalVault - Giấy tờ được bảo vệ",
                $"Mật khẩu giải nén: {zipPassword}",
                new EmailAttachment("Đơn đề nghị.bin", "application/zip", zipBytes),
                default);
        }
        catch (WorkflowException ex) { nonZipStatus = ex.StatusCode; }
        check(nonZipStatus == 503, "smtp attachment failure with non-zip Vietnamese filename returns 503 without FormatException");

        // RFC 2183 Content-Disposition MIME serialization regression test using SmtpClient SpecifiedPickupDirectory
        var pickupDir = Path.Combine(Path.GetTempPath(), "dv-smtp-pickup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pickupDir);
        try
        {
            using var pickupClient = new SmtpClient
            {
                DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory,
                PickupDirectoryLocation = pickupDir
            };

            var dispositionName = PasswordZipArchive.BuildZipFileName("Giấy chứng tử.zip");
            using (var goodMsg = new MailMessage("sender@example.test", "recipient@example.test", "DigitalVault - Giấy tờ", $"Mật khẩu: {zipPassword}"))
            using (var goodMs = new MemoryStream(zipBytes, writable: false))
            using (var goodAtt = new Attachment(goodMs, "Giấy chứng tử.zip", "application/zip") { NameEncoding = System.Text.Encoding.UTF8 })
            {
                if (goodAtt.ContentDisposition is not null)
                    goodAtt.ContentDisposition.FileName = dispositionName;
                goodMsg.Attachments.Add(goodAtt);
                pickupClient.Send(goodMsg);
            }

            var emlFiles = Directory.GetFiles(pickupDir, "*.eml");
            check(emlFiles.Length == 1, "SmtpClient pickup directory writes .eml with ASCII Content-Disposition filename");
            var emlText = File.ReadAllText(emlFiles[0]);
            check(emlText.Contains("Content-Type: application/zip", StringComparison.OrdinalIgnoreCase) &&
                  emlText.Contains("filename=Giay_chung_tu.zip", StringComparison.OrdinalIgnoreCase),
                "generated MIME .eml contains application/zip and RFC 2183 ASCII filename");
        }
        finally
        {
            if (Directory.Exists(pickupDir))
                Directory.Delete(pickupDir, recursive: true);
        }
    }
}
