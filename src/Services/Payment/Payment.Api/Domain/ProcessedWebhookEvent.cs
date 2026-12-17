namespace ShopScale.PaymentService.Domain;

/// <summary>A Stripe event already handled. Stripe may send the same event more than once (§6.5).</summary>
public class ProcessedWebhookEvent(string eventId, string type, DateTimeOffset receivedAt)
{
    public string EventId { get; private set; } = eventId;
    public string Type { get; private set; } = type;
    public DateTimeOffset ReceivedAt { get; private set; } = receivedAt;
}
