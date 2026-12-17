using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace ShopScale.NotificationService.Senders;

/// <summary>
/// Sends email over SMTP with MailKit (MIT licence). Microsoft recommends MailKit over the old
/// System.Net.Mail.SmtpClient, which doesn't support modern protocols well.
/// One connection per email: simple, and fine for the volume of a shop's order emails.
/// </summary>
public class SmtpEmailSender(IOptions<SmtpOptions> options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var smtp = options.Value;

        var mime = new MimeMessage();
        mime.From.Add(MailboxAddress.Parse(smtp.From));
        mime.To.Add(new MailboxAddress(message.ToName, message.ToAddress));
        mime.Subject = message.Subject;
        // multipart/alternative: the same content as text and as HTML.
        mime.Body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody }.ToMessageBody();

        using var client = new SmtpClient();
        // Encrypt if the server offers it (real providers); Mailpit doesn't, so it stays plain there.
        await client.ConnectAsync(smtp.Host, smtp.Port, SecureSocketOptions.StartTlsWhenAvailable, ct);
        if (!string.IsNullOrEmpty(smtp.UserName))
            await client.AuthenticateAsync(smtp.UserName, smtp.Password ?? "", ct);
        await client.SendAsync(new SendRequest(mime), ct); // MailKit 5: envelope taken from the headers
        await client.DisconnectAsync(quit: true, ct);
    }
}
