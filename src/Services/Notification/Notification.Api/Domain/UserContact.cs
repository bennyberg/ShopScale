namespace ShopScale.NotificationService.Domain;

/// <summary>
/// Notification's own copy of how to reach a user (DESIGN.md D6): built from User's events, so
/// sending an email never needs a call to the User service. Same rules as Order's product catalog
/// (D43): an event is applied only if its Version is newer than the stored one.
/// </summary>
public class UserContact
{
    public Guid UserId { get; private set; }
    public string Email { get; private set; } = "";
    public string? Phone { get; private set; }
    public string Name { get; private set; } = "";

    /// <summary>User's contact Version from the last event applied. Older or repeated events are ignored.</summary>
    public long Version { get; private set; }

    /// <summary>The account was deleted: the contact details are erased, only this marker is kept.</summary>
    public bool IsDeleted { get; private set; }

    /// <summary>When this row was last changed by an event (for troubleshooting).</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Postgres xmin: two consumers updating the same row at once makes one of them retry.</summary>
    public uint RowVersion { get; private set; }

    private UserContact() { } // for EF Core

    public static UserContact Live(Guid userId, string email, string? phone, string name, long version, DateTimeOffset now)
    {
        var contact = new UserContact { UserId = userId };
        contact.SetLive(email, phone, name, version, now);
        return contact;
    }

    /// <summary>
    /// A deleted user we never saw registered (the delete arrived first). Kept so that the late
    /// "registered" event, which has a lower version, can't bring the contact back.
    /// </summary>
    public static UserContact Tombstone(Guid userId, long version, DateTimeOffset now) =>
        new() { UserId = userId, Version = version, IsDeleted = true, UpdatedAt = now };

    /// <summary>Applies a full-state event if it's newer than what we have. Returns false if ignored.</summary>
    public bool TryApplyState(string email, string? phone, string name, long version, DateTimeOffset now)
    {
        if (version <= Version)
            return false;
        SetLive(email, phone, name, version, now);
        return true;
    }

    /// <summary>Erases the contact details if the delete is newer than what we have.</summary>
    public bool TryApplyDelete(long version, DateTimeOffset now)
    {
        if (version <= Version)
            return false;
        Email = "";
        Phone = null;
        Name = "";
        IsDeleted = true;
        Version = version;
        UpdatedAt = now;
        return true;
    }

    private void SetLive(string email, string? phone, string name, long version, DateTimeOffset now)
    {
        Email = email;
        Phone = phone;
        Name = name;
        Version = version;
        IsDeleted = false;
        UpdatedAt = now;
    }
}
