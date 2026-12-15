using System.Collections.Concurrent;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
namespace DigitalVault.BLL.Security;

public sealed class MailOptions
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string From { get; set; } = "";
}
public sealed record EmailAttachment(string FileName, string ContentType, byte[] Content);

public interface IOtpSender
{
    Task Send(string email, string code, CancellationToken ct);
    Task Send(string email, string code, int expiryMinutes, CancellationToken ct) => Send(email, code, ct);
    Task SendEmail(string email, string subject, string body, CancellationToken ct); // BỔ SUNG
    Task SendEmailWithAttachment(string email, string subject, string body, EmailAttachment attachment, CancellationToken ct)
        => SendEmail(email, subject, body, ct);
}
public sealed class SmtpOtpSender(MailOptions options, ILogger<SmtpOtpSender>? logger = null) : IOtpSender
{
    public Task Send(string email, string code, CancellationToken ct)
        => Send(email, code, 5, ct);

    public async Task Send(string email, string code, int expiryMinutes, CancellationToken ct)
    {
        await SendEmail(
            email,
            "DigitalVault identity verification",
            $"Your code is {code}. It expires in {expiryMinutes} minutes. Do not share this code.",
            ct
        );
    }

    // BỔ SUNG HÀM NÀY
    public Task SendEmail(string email, string subject, string body, CancellationToken ct)
        => SendMessageAsync(email, subject, body, null, ct);

    public Task SendEmailWithAttachment(string email, string subject, string body, EmailAttachment attachment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        return SendMessageAsync(email, subject, body, attachment, ct);
    }

    private async Task SendMessageAsync(string email, string subject, string body, EmailAttachment? attachment, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(options.Host) || !MailAddress.TryCreate(options.From, out _) || options.Port is < 1 or > 65535)
            throw new WorkflowException(503, "OTP email delivery is not configured.");

        using var client = new SmtpClient(options.Host, options.Port)
        {
            EnableSsl = true,
            Credentials = new NetworkCredential(options.Username, options.Password)
        };

        using var message = new MailMessage(options.From, email, subject, body);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        MemoryStream? attachmentStream = null;
        Attachment? mailAttachment = null;
        try
        {
            if (attachment is not null)
            {
                attachmentStream = new MemoryStream(attachment.Content, writable: false);
                mailAttachment = new Attachment(attachmentStream, attachment.FileName, attachment.ContentType)
                {
                    NameEncoding = Encoding.UTF8
                };
                if (mailAttachment.ContentDisposition is not null)
                    mailAttachment.ContentDisposition.FileName = ToAsciiDispositionFileName(attachment.FileName);
                message.Attachments.Add(mailAttachment);
            }

            await client.SendMailAsync(message, timeout.Token);
        }
        catch (SmtpException ex)
        {
            // Client chỉ nhận câu chung; nguyên nhân thật (sai tài khoản, bị chặn cổng, TLS...) ghi vào log, không kèm mật khẩu hay người nhận
            logger?.LogError(ex, "SMTP delivery failed via {Host}:{Port}", options.Host, options.Port);
            throw new WorkflowException(503, "Email delivery failed. Please retry later.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new WorkflowException(503, "Email delivery timed out. Please retry later.");
        }
        finally
        {
            mailAttachment?.Dispose();
            attachmentStream?.Dispose();
        }
    }

    private static string ToAsciiDispositionFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return "attachment.zip";

        var sanitized = PasswordZipArchive.SanitizeEntryFileName(fileName);
        if (sanitized.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return PasswordZipArchive.BuildZipFileName(sanitized);

        var sb = new StringBuilder(sanitized.Length);
        foreach (var ch in sanitized)
        {
            var isSafe = (ch >= 'a' && ch <= 'z')
                || (ch >= 'A' && ch <= 'Z')
                || (ch >= '0' && ch <= '9')
                || ch == '-'
                || ch == '_'
                || ch == '.';
            sb.Append(isSafe ? ch : '_');
        }

        var result = sb.ToString().Trim();
        if (result.Length == 0 || result.All(c => c == '.'))
            return "attachment.zip";

        return result.Length > 255 ? result[..255] : result;
    }
}
public sealed record OtpChallenge(string ChallengeId, DateTime ExpiresAt);
public sealed class OtpService(IOtpSender sender, IServiceScopeFactory? scopeFactory = null)
{
    private sealed class State(int user, string session, byte[] hash, DateTime expires)
    {
        public int User { get; } = user;
        public string Session { get; } = session;
        public byte[] Hash { get; } = hash;
        public DateTime Expires { get; } = expires;
        public int Attempts { get; set; }
    }
    private readonly ConcurrentDictionary<string, State> challenges = new();
    private readonly ConcurrentDictionary<int, DateTime> sent = new();
    private readonly ConcurrentDictionary<string, DateTime> verified = new();
    private readonly SemaphoreSlim sendLock = new(1, 1);
    public async Task<OtpChallenge> Request(int user, string session, string email, CancellationToken ct)
    {
        var expiryMinutes = await SystemSettingsScopeReader.GetIntAsync(scopeFactory, SystemSettingKeys.OtpExpiryMinutes, 5, ct);
        await sendLock.WaitAsync(ct);
        try
        {
            var now = DateTime.UtcNow;
            foreach (var entry in challenges.Where(x => x.Value.Expires <= now).ToArray()) challenges.TryRemove(entry.Key, out _);
            foreach (var entry in verified.Where(x => x.Value <= now).ToArray()) verified.TryRemove(entry.Key, out _);
            foreach (var entry in sent.Where(x => x.Value <= now.AddMinutes(-1)).ToArray()) sent.TryRemove(entry.Key, out _);
            if (sent.ContainsKey(user)) throw new WorkflowException(429, "Wait 60 seconds before requesting another OTP.");
            var code = RandomNumberGenerator.GetInt32(1000000).ToString("D6");
            var id = Guid.NewGuid().ToString("N"); var expires = now.AddMinutes(expiryMinutes);
            await sender.Send(email, code, expiryMinutes, ct);
            foreach (var entry in challenges.Where(x => x.Value.User == user).ToArray()) challenges.TryRemove(entry.Key, out _);
            challenges[id] = new State(user, session, SHA256.HashData(Encoding.UTF8.GetBytes(id + code)), expires);
            sent[user] = now; verified.TryRemove(session, out _);
            return new OtpChallenge(id, expires);
        }
        finally { sendLock.Release(); }
    }
    public void Verify(int user, string session, string id, string code)
    {
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(code) || code.Length != 6 || !challenges.TryGetValue(id, out var state))
            throw new WorkflowException(400, "Invalid or expired OTP.");
        lock (state)
        {
            if (state.User != user || state.Session != session || state.Expires <= DateTime.UtcNow || state.Attempts >= 5)
                throw new WorkflowException(400, "Invalid or expired OTP.");
            state.Attempts++;
            if (!CryptographicOperations.FixedTimeEquals(state.Hash, SHA256.HashData(Encoding.UTF8.GetBytes(id + code))))
                throw new WorkflowException(400, "Invalid or expired OTP.");
            if (!challenges.TryRemove(id, out _)) throw new WorkflowException(400, "OTP already consumed.");
            verified[session] = DateTime.UtcNow.AddMinutes(15);
        }
    }
    public void RequireVerified(string session)
    {
        if (!verified.TryGetValue(session, out var expires) || expires <= DateTime.UtcNow)
            throw new WorkflowException(403, "Verify beneficiary identity using OTP first.");
    }
    public void Revoke(string session)
    {
        verified.TryRemove(session, out _);
        foreach (var entry in challenges.Where(x => x.Value.Session == session).ToArray()) challenges.TryRemove(entry.Key, out _);
    }


}
