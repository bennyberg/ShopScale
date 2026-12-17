using MassTransit;
using Microsoft.EntityFrameworkCore;
using ShopScale.Contracts.Orders;
using ShopScale.NotificationService.Data;
using ShopScale.NotificationService.Domain;
using ShopScale.NotificationService.Senders;

namespace ShopScale.NotificationService.Notifications;

/// <summary>
/// Tells the customer about their order: an email, and a text if they gave a phone number (D58).
///
/// Order of work for each event:
///  1. Already in NotificationLog for this (kind, order)? Then it was sent: do nothing.
///  2. No contact yet? Throw, so the message is retried later (§6.6).
///  3. Send, then add the log row. The outbox filter (D44) commits the row after Consume returns.
///
/// An email can't be part of a database transaction, so this is "at least once": if sending works
/// but the commit fails, the retry sends the email again. Duplicates are rare and harmless; a lost
/// email (log first, send later) would be worse (D59).
/// </summary>
public class OrderNotificationsConsumer(
    NotificationDbContext db,
    IEmailSender email,
    ISmsSender sms,
    TimeProvider clock,
    ILogger<OrderNotificationsConsumer> logger)
    : IConsumer<OrderConfirmed>, IConsumer<OrderCancelled>
{
    public Task Consume(ConsumeContext<OrderConfirmed> context)
    {
        var m = context.Message;
        return NotifyAsync(NotificationKind.OrderConfirmed, m.OrderId, m.UserId,
            contact => OrderMessages.ConfirmedEmail(contact, m), OrderMessages.ConfirmedText(m), context.CancellationToken);
    }

    public Task Consume(ConsumeContext<OrderCancelled> context)
    {
        var m = context.Message;
        return NotifyAsync(NotificationKind.OrderCancelled, m.OrderId, m.UserId,
            contact => OrderMessages.CancelledEmail(contact, m), OrderMessages.CancelledText(m), context.CancellationToken);
    }

    private async Task NotifyAsync(
        NotificationKind kind, Guid orderId, Guid userId,
        Func<UserContact, EmailMessage> buildEmail, string text, CancellationToken ct)
    {
        if (await db.NotificationLog.AnyAsync(n => n.Kind == kind && n.OrderId == orderId, ct))
        {
            logger.LogInformation("{Kind} for order {OrderId} was already sent", kind, orderId);
            return;
        }

        var contact = await db.UserContacts.AsNoTracking().SingleOrDefaultAsync(c => c.UserId == userId, ct)
            ?? throw new ContactNotFoundException(userId);
        if (contact.IsDeleted)
        {
            logger.LogInformation("{Kind} for order {OrderId} not sent: user {UserId} was deleted", kind, orderId, userId);
            return;
        }

        await email.SendAsync(buildEmail(contact), ct);
        if (contact.Phone is { Length: > 0 } phone)
            await sms.SendAsync(phone, text, ct);

        db.NotificationLog.Add(NotificationLogEntry.Sent(kind, orderId, userId, contact.Email, contact.Phone, clock.GetUtcNow()));
        logger.LogInformation("Sent {Kind} for order {OrderId} to user {UserId}", kind, orderId, userId);
    }
}
