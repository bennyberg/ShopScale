using ShopScale.Contracts.Orders;
using ShopScale.Contracts.Users;
using ShopScale.Testing;

namespace ShopScale.Notification.Tests;

/// <summary>An order message's OrderId reaches the log lines and the span of its handling (D60).</summary>
public class OrderContextTelemetryTests(NotificationApiFactory factory) : IClassFixture<NotificationApiFactory>
{
    [Fact]
    public async Task Logs_and_span_of_an_order_message_carry_its_OrderId()
    {
        using var spans = new SpanCapture("MassTransit");
        var userId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        await factory.PublishAsync(new UserRegistered(userId, $"{userId:N}@example.test", null, "Ann", 1));

        await factory.PublishAsync(new OrderCancelled(orderId, userId, "Cancelled by customer"));

        // The per-message summary line (D60), written by the filter just after the consumer returns.
        static bool Handled(Serilog.Events.LogEvent e) => e.MessageTemplate.Text.StartsWith("Handled {MessageType}")
            && e.Properties["MessageType"].ToString() == "\"OrderCancelled\"";
        var logs = await LogCapture.WaitForAsync("OrderId", orderId.ToString(), Handled);
        Assert.Contains(logs, e => e.MessageTemplate.Text.StartsWith("Sent {Kind}"));
        Assert.Contains(logs, Handled);
        await spans.WithTagAsync("order.id", orderId.ToString());
    }
}
