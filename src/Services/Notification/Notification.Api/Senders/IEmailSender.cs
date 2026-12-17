namespace ShopScale.NotificationService.Senders;

/// <summary>An email with a plain-text part and an HTML part (mail apps show the one they prefer).</summary>
public record EmailMessage(string ToAddress, string ToName, string Subject, string TextBody, string HtmlBody);

/// <summary>
/// Sends an email (DESIGN.md §6.6). The consumers only know this interface: SMTP to Mailpit in
/// development; a provider such as SendGrid can replace it in production without touching them.
/// </summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct);
}
