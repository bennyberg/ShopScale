namespace ShopScale.NotificationService.Notifications;

/// <summary>
/// An order event arrived before the user's contact details (DESIGN.md §6.6). Thrown on purpose:
/// MassTransit retries the message (immediately, then after 5 s, 30 s and 2 min), by which time
/// UserRegistered has usually arrived. If not, the message ends up in the "_error" queue.
/// </summary>
public class ContactNotFoundException(Guid userId)
    : Exception($"No contact details for user {userId} yet.");
