using ShopScale.OrderService.Domain;
using DomainOrder = ShopScale.OrderService.Domain.Order;

namespace ShopScale.Order.Tests;

/// <summary>Plain unit tests of the status rules on the Order entity (D35). No database, no HTTP.</summary>
public class OrderStatusRulesTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private static DomainOrder OrderIn(OrderStatus status)
    {
        var order = DomainOrder.Submit(Guid.NewGuid(), "key", "USD", [new OrderLine(Guid.NewGuid(), "Thing", 2, 500)], Now);
        order.ForceStatus(status);
        return order;
    }

    [Fact]
    public void Submit_computes_the_total_from_the_lines()
    {
        var order = DomainOrder.Submit(Guid.NewGuid(), "key", "USD",
            [new OrderLine(Guid.NewGuid(), "A", 2, 500), new OrderLine(Guid.NewGuid(), "B", 1, 250)], Now);

        Assert.Equal(1250, order.TotalCents);
        Assert.Equal(OrderStatus.Submitted, order.Status);
    }

    [Theory]
    [InlineData(OrderStatus.Submitted, true)]
    [InlineData(OrderStatus.AwaitingPayment, true)]
    [InlineData(OrderStatus.ReservingStock, false)]
    [InlineData(OrderStatus.Confirmed, false)]
    [InlineData(OrderStatus.Shipped, false)]
    [InlineData(OrderStatus.Delivered, false)]
    [InlineData(OrderStatus.Cancelled, false)]
    public void Customer_can_cancel_only_before_payment(OrderStatus from, bool allowed)
    {
        var order = OrderIn(from);

        Assert.Equal(allowed, order.TryCancel("test", Now));
        Assert.Equal(allowed ? OrderStatus.Cancelled : from, order.Status);
    }

    [Theory]
    [InlineData(OrderStatus.Confirmed, OrderStatus.Shipped, true)]
    [InlineData(OrderStatus.Shipped, OrderStatus.Delivered, true)]
    [InlineData(OrderStatus.Submitted, OrderStatus.Shipped, false)]
    [InlineData(OrderStatus.AwaitingPayment, OrderStatus.Shipped, false)]
    [InlineData(OrderStatus.Confirmed, OrderStatus.Delivered, false)]
    [InlineData(OrderStatus.Cancelled, OrderStatus.Shipped, false)]
    [InlineData(OrderStatus.Delivered, OrderStatus.Shipped, false)]
    [InlineData(OrderStatus.Shipped, OrderStatus.Shipped, false)]
    public void Admin_can_only_move_forward_from_confirmed(OrderStatus from, OrderStatus to, bool allowed)
    {
        var order = OrderIn(from);

        Assert.Equal(allowed, order.TryAdvanceTo(to, Now));
        Assert.Equal(allowed ? to : from, order.Status);
    }
}
