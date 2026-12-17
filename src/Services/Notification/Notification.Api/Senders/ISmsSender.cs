namespace ShopScale.NotificationService.Senders;

/// <summary>Sends a text message (DESIGN.md §6.6). Twilio in production, later (D58).</summary>
public interface ISmsSender
{
    Task SendAsync(string phone, string text, CancellationToken ct);
}

/// <summary>
/// Development stand-in (D58): nothing can receive an SMS locally, so it's written to the log,
/// where the Aspire dashboard or `docker compose logs notification` shows it.
/// </summary>
public class LoggingSmsSender(ILogger<LoggingSmsSender> logger) : ISmsSender
{
    public Task SendAsync(string phone, string text, CancellationToken ct)
    {
        logger.LogInformation("SMS to {Phone}: {Text}", phone, text);
        return Task.CompletedTask;
    }
}
