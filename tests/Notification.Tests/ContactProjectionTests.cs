using ShopScale.Contracts.Users;

namespace ShopScale.Notification.Tests;

/// <summary>Notification's copy of user contacts follows User's events, newest version wins (D6, D57).</summary>
public class ContactProjectionTests(NotificationApiFactory factory) : IClassFixture<NotificationApiFactory>
{
    [Fact]
    public async Task UserRegistered_creates_the_contact()
    {
        var userId = Guid.NewGuid();

        await factory.PublishAsync(new UserRegistered(userId, "ann@example.test", "+15550100", "Ann", 1));

        var contact = await factory.FindContactAsync(userId);
        Assert.NotNull(contact);
        Assert.Equal(("ann@example.test", "+15550100", "Ann", 1L), (contact.Email, contact.Phone, contact.Name, contact.Version));
    }

    [Fact]
    public async Task Newer_change_is_applied_and_older_one_ignored()
    {
        var userId = Guid.NewGuid();
        await factory.PublishAsync(new UserRegistered(userId, "bob@example.test", null, "Bob", 1));

        await factory.PublishAsync(new UserContactChanged(userId, "bob@example.test", "+15550101", "Bobby", 3));
        await factory.PublishAsync(new UserContactChanged(userId, "bob@example.test", "+15550199", "Old Bob", 2)); // late

        var contact = await factory.FindContactAsync(userId);
        Assert.Equal(("+15550101", "Bobby", 3L), (contact!.Phone, contact.Name, contact.Version));
    }

    [Fact]
    public async Task Change_without_registration_creates_the_contact()
    {
        // What the republish sends for users who registered before User published events.
        var userId = Guid.NewGuid();

        await factory.PublishAsync(new UserContactChanged(userId, "cy@example.test", null, "Cy", 1));

        Assert.Equal("cy@example.test", (await factory.FindContactAsync(userId))!.Email);
    }

    [Fact]
    public async Task UserDeleted_erases_the_details_and_a_late_registration_cannot_bring_them_back()
    {
        var userId = Guid.NewGuid();
        await factory.PublishAsync(new UserRegistered(userId, "dee@example.test", "+15550102", "Dee", 1));

        await factory.PublishAsync(new UserDeleted(userId, 2));
        await factory.PublishAsync(new UserContactChanged(userId, "dee@example.test", "+15550102", "Dee", 1)); // late

        var contact = await factory.FindContactAsync(userId);
        Assert.True(contact!.IsDeleted);
        Assert.Equal(("", null, ""), (contact.Email, contact.Phone, contact.Name));
    }

    [Fact]
    public async Task UserDeleted_before_registration_leaves_a_tombstone()
    {
        var userId = Guid.NewGuid();

        await factory.PublishAsync(new UserDeleted(userId, 2));
        await factory.PublishAsync(new UserRegistered(userId, "eve@example.test", null, "Eve", 1));

        var contact = await factory.FindContactAsync(userId);
        Assert.True(contact!.IsDeleted);
        Assert.Equal("", contact.Email);
    }
}
