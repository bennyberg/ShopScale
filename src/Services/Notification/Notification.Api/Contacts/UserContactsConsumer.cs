using MassTransit;
using ShopScale.Contracts.Users;
using ShopScale.NotificationService.Data;
using ShopScale.NotificationService.Domain;

namespace ShopScale.NotificationService.Contacts;

/// <summary>
/// Keeps <see cref="UserContact"/> rows in step with User's events (D6, D57).
///
/// RabbitMQ doesn't promise order, and messages can arrive twice, so every event carries the
/// user's contact Version and we only apply an event that is newer than the stored row.
///
/// No SaveChanges here: the EF outbox filter around every consumer (ServiceDefaults, D44) saves
/// our changes and records the message in the inbox in one transaction, after Consume returns.
/// </summary>
public class UserContactsConsumer(NotificationDbContext db, TimeProvider clock, ILogger<UserContactsConsumer> logger)
    : IConsumer<UserRegistered>, IConsumer<UserContactChanged>, IConsumer<UserDeleted>
{
    public Task Consume(ConsumeContext<UserRegistered> context)
    {
        var m = context.Message;
        return ApplyStateAsync(m.UserId, m.Email, m.Phone, m.Name, m.Version, context.CancellationToken);
    }

    public Task Consume(ConsumeContext<UserContactChanged> context)
    {
        var m = context.Message;
        return ApplyStateAsync(m.UserId, m.Email, m.Phone, m.Name, m.Version, context.CancellationToken);
    }

    public async Task Consume(ConsumeContext<UserDeleted> context)
    {
        var m = context.Message;
        var now = clock.GetUtcNow();
        var contact = await db.UserContacts.FindAsync([m.UserId], context.CancellationToken);

        if (contact is null)
            db.UserContacts.Add(UserContact.Tombstone(m.UserId, m.Version, now));
        else if (!contact.TryApplyDelete(m.Version, now))
            LogIgnored(m.UserId, m.Version, contact.Version);
    }

    private async Task ApplyStateAsync(Guid userId, string email, string? phone, string name, long version, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var contact = await db.UserContacts.FindAsync([userId], ct);

        if (contact is null)
            db.UserContacts.Add(UserContact.Live(userId, email, phone, name, version, now));
        else if (!contact.TryApplyState(email, phone, name, version, now))
            LogIgnored(userId, version, contact.Version);
    }

    private void LogIgnored(Guid userId, long version, long stored) =>
        logger.LogDebug("Ignored user {UserId} event v{Version}: already at v{StoredVersion}", userId, version, stored);
}
