namespace ShopScale.NotificationService.Domain;

/// <summary>What a notification is about. Stored as text.</summary>
public enum NotificationKind
{
    OrderConfirmed,
    OrderCancelled,
}

/// <summary>
/// One row per notification sent (DESIGN.md §6.6). The unique (Kind, OrderId) pair means a customer
/// gets each kind of message once per order, even if the event is published twice with different
/// MessageIds, which the inbox alone wouldn't catch (§9.2).
/// </summary>
public class NotificationLogEntry
{
    public Guid Id { get; private set; }
    public NotificationKind Kind { get; private set; }
    public Guid OrderId { get; private set; }
    public Guid UserId { get; private set; }

    /// <summary>Where the email went (troubleshooting: "did the customer get it?").</summary>
    public string Email { get; private set; } = "";

    /// <summary>The phone the SMS went to, or null if none was sent.</summary>
    public string? SmsPhone { get; private set; }

    public DateTimeOffset SentAt { get; private set; }

    private NotificationLogEntry() { } // for EF Core

    public static NotificationLogEntry Sent(NotificationKind kind, Guid orderId, Guid userId, string email, string? smsPhone, DateTimeOffset now) =>
        new() { Id = Guid.NewGuid(), Kind = kind, OrderId = orderId, UserId = userId, Email = email, SmsPhone = smsPhone, SentAt = now };
}
