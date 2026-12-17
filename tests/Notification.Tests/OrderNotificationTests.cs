using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using ShopScale.Contracts.Orders;
using ShopScale.Contracts.Users;
using ShopScale.NotificationService.Domain;
using ShopScale.NotificationService.Notifications;
using ShopScale.Testing;

namespace ShopScale.Notification.Tests;

/// <summary>Order events become an email, plus a text when the user has a phone (§6.6, D58, D59).</summary>
public class OrderNotificationTests(NotificationApiFactory factory) : IClassFixture<NotificationApiFactory>
{
    private static OrderConfirmed Confirmed(Guid userId, params OrderConfirmedItem[] items) =>
        new(Guid.NewGuid(), userId, items.Sum(i => i.UnitPriceCents * i.Qty), "USD", items);

    private async Task<(Guid UserId, string Email)> RegisterAsync(string? phone = null)
    {
        var userId = Guid.NewGuid();
        var email = $"{userId:N}@example.test";
        await factory.PublishAsync(new UserRegistered(userId, email, phone, "Ann", 1));
        return (userId, email);
    }

    [Fact]
    public async Task OrderConfirmed_sends_an_email_with_the_items_and_total()
    {
        var (userId, email) = await RegisterAsync();
        var order = Confirmed(userId,
            new OrderConfirmedItem(Guid.NewGuid(), "Desk lamp", 2, 1000),
            new OrderConfirmedItem(Guid.NewGuid(), "Mug", 1, 1050));

        await factory.PublishAsync(order);

        var sent = Assert.Single(factory.Emails.To(email));
        Assert.Equal($"Your ShopScale order {OrderMessages.ShortNumber(order.OrderId)} is confirmed", sent.Subject);
        Assert.Equal("Ann", sent.ToName);
        foreach (var part in new[] { sent.TextBody, sent.HtmlBody })
        {
            Assert.Contains("Desk lamp", part);
            Assert.Contains("20.00 USD", part); // 2 x 10.00
            Assert.Contains("10.50 USD", part);
            Assert.Contains("30.50 USD", part); // total
        }

        var log = Assert.Single(await factory.LogForAsync(order.OrderId));
        Assert.Equal((NotificationKind.OrderConfirmed, email, (string?)null), (log.Kind, log.Email, log.SmsPhone));
    }

    [Fact]
    public async Task A_user_with_a_phone_also_gets_a_text()
    {
        var phone = "+1555" + Random.Shared.Next(1_000_000, 9_999_999);
        var (userId, email) = await RegisterAsync(phone);
        var order = Confirmed(userId, new OrderConfirmedItem(Guid.NewGuid(), "Mug", 1, 1000));

        await factory.PublishAsync(order);

        Assert.Single(factory.Emails.To(email));
        var text = Assert.Single(factory.Texts.To(phone));
        Assert.Contains("10.00 USD", text);
        Assert.Equal(phone, Assert.Single(await factory.LogForAsync(order.OrderId)).SmsPhone);
    }

    [Fact]
    public async Task OrderCancelled_sends_an_email_with_the_reason()
    {
        var (userId, email) = await RegisterAsync();
        var orderId = Guid.NewGuid();

        await factory.PublishAsync(new OrderCancelled(orderId, userId, "Payment failed: Card declined"));

        var sent = Assert.Single(factory.Emails.To(email));
        Assert.Contains("was cancelled", sent.Subject);
        Assert.Contains("Reason: Payment failed: Card declined", sent.TextBody);
    }

    [Fact]
    public async Task The_same_event_published_twice_sends_one_email()
    {
        var (userId, email) = await RegisterAsync();
        var order = Confirmed(userId, new OrderConfirmedItem(Guid.NewGuid(), "Mug", 1, 1000));

        // Two publishes = two MessageIds, so the inbox doesn't catch it; NotificationLog does.
        await factory.PublishAsync(order);
        await factory.PublishAsync(order);

        Assert.Single(factory.Emails.To(email));
        Assert.Single(await factory.LogForAsync(order.OrderId));
    }

    [Fact]
    public async Task Text_from_outside_is_html_encoded()
    {
        var (userId, email) = await RegisterAsync();
        var order = Confirmed(userId, new OrderConfirmedItem(Guid.NewGuid(), "<script>alert(1)</script>", 1, 1000));

        await factory.PublishAsync(order);

        var sent = Assert.Single(factory.Emails.To(email));
        Assert.DoesNotContain("<script>", sent.HtmlBody);
        Assert.Contains("&lt;script&gt;", sent.HtmlBody);
        Assert.Contains("<script>", sent.TextBody); // plain text is shown as-is, nothing to encode
    }

    [Fact]
    public async Task Order_event_before_the_contact_fails_so_it_is_retried_later()
    {
        var userId = Guid.NewGuid();
        var email = $"{userId:N}@example.test";
        var order = Confirmed(userId, new OrderConfirmedItem(Guid.NewGuid(), "Mug", 1, 1000));
        var harness = factory.Services.GetRequiredService<ITestHarness>();

        // No contact yet: the consumer throws (with RabbitMQ: redelivered after 5 s, 30 s, 2 min).
        var messageId = NewId.NextGuid();
        await harness.Bus.Publish(order, ctx => ctx.MessageId = messageId);
        Assert.IsType<ContactNotFoundException>(await harness.FaultedAsync<OrderConfirmed>(messageId));
        Assert.Empty(await factory.LogForAsync(order.OrderId));

        // The registration arrives, then the order event comes round again.
        await factory.PublishAsync(new UserRegistered(userId, email, null, "Late", 1));
        await factory.PublishAsync(order);

        Assert.Single(factory.Emails.To(email));
    }

    [Fact]
    public async Task A_deleted_user_gets_nothing()
    {
        var (userId, email) = await RegisterAsync();
        await factory.PublishAsync(new UserDeleted(userId, 2));

        await factory.PublishAsync(new OrderCancelled(Guid.NewGuid(), userId, "Cancelled by customer"));

        Assert.Empty(factory.Emails.To(email));
    }
}
