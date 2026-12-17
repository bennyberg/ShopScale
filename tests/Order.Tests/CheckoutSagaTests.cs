using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using ShopScale.Contracts.Orders;
using ShopScale.Contracts.Stock;
using ShopScale.OrderService.Checkout;
using ShopScale.OrderService.Checkout.Saga;
using ShopScale.OrderService.Contracts;
using ShopScale.OrderService.Domain;
using ShopScale.Testing;

namespace ShopScale.Order.Tests;

/// <summary>
/// The checkout saga (DESIGN.md §7). Product isn't running here: the tests play its part by
/// publishing StockReserved / StockReservationFailed, and check what the saga sent to it.
/// </summary>
public class CheckoutSagaTests(OrderApiFactory factory) : IClassFixture<OrderApiFactory>
{
    private ITestHarness Harness => factory.Services.GetRequiredService<ITestHarness>();

    [Fact]
    public async Task Checkout_starts_the_saga_which_asks_product_to_reserve_the_items()
    {
        var (client, mug, _) = NewCustomer();

        var orderId = await CheckoutAsync(client);

        await factory.WaitForStatusAsync(orderId, OrderStatus.ReservingStock);
        var reserve = await SentAsync<ReserveStock>(orderId);
        Assert.Equal([new StockItem(mug, 2)], reserve.Items);
    }

    [Fact]
    public async Task Reserved_stock_moves_the_order_to_awaiting_payment()
    {
        var (client, _, _) = NewCustomer();
        var orderId = await ReservingAsync(client);

        await Harness.Bus.Publish(new StockReserved(orderId));

        await factory.WaitForStatusAsync(orderId, OrderStatus.AwaitingPayment);
    }

    [Fact]
    public async Task Out_of_stock_cancels_the_order_and_announces_it()
    {
        var (client, mug, userId) = NewCustomer();
        var orderId = await ReservingAsync(client);

        await Harness.Bus.Publish(new StockReservationFailed(orderId, "Not enough stock", [new FailedStockItem(mug, 2, 1)]));

        var order = await factory.WaitForStatusAsync(orderId, OrderStatus.Cancelled);
        Assert.Equal(CheckoutStateMachine.OutOfStockReason, order.CancelReason);
        var cancelled = await PublishedAsync<OrderCancelled>(orderId);
        Assert.Equal((userId, CheckoutStateMachine.OutOfStockReason), (cancelled.UserId, cancelled.Reason));
    }

    [Fact]
    public async Task Cancel_while_awaiting_payment_releases_the_stock()
    {
        var (client, _, _) = NewCustomer();
        var orderId = await ReservingAsync(client);
        await Harness.Bus.Publish(new StockReserved(orderId));
        await factory.WaitForStatusAsync(orderId, OrderStatus.AwaitingPayment);

        var response = await client.PostAsync($"/orders/{orderId}/cancel", null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var order = await factory.WaitForStatusAsync(orderId, OrderStatus.Cancelled);
        Assert.Equal("Cancelled by customer", order.CancelReason);
        await SentAsync<ReleaseStock>(orderId);
        await PublishedAsync<OrderCancelled>(orderId);
    }

    [Fact]
    public async Task Cancel_while_reserving_cancels_now_and_releases_a_reservation_that_arrives_later()
    {
        var (client, _, _) = NewCustomer();
        var orderId = await ReservingAsync(client);

        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync($"/orders/{orderId}/cancel", null)).StatusCode);
        await factory.WaitForStatusAsync(orderId, OrderStatus.Cancelled);

        // Product reserved the stock before it heard about the cancel (D49).
        await Harness.Bus.Publish(new StockReserved(orderId));

        await SentAsync<ReleaseStock>(orderId);
        Assert.Equal(OrderStatus.Cancelled, (await factory.WaitForStatusAsync(orderId, OrderStatus.Cancelled)).Status);
    }

    [Fact]
    public async Task Repeated_replies_change_nothing()
    {
        var (client, _, _) = NewCustomer();
        var orderId = await ReservingAsync(client);

        await Harness.Bus.Publish(new StockReserved(orderId));
        await factory.WaitForStatusAsync(orderId, OrderStatus.AwaitingPayment);
        await Harness.Bus.Publish(new StockReserved(orderId));
        await Harness.Bus.Publish(new StockReservationFailed(orderId, "late", []));

        // The saga handled both (no error), and the order is still waiting for payment.
        await Harness.ConsumedAsync<StockReservationFailed>(m => m.OrderId == orderId);
        await Task.Delay(500);
        Assert.Equal(OrderStatus.AwaitingPayment, (await factory.WaitForStatusAsync(orderId, OrderStatus.AwaitingPayment)).Status);
    }

    // ---------- helpers ----------

    private (HttpClient Client, Guid Mug, Guid UserId) NewCustomer()
    {
        var userId = Guid.NewGuid();
        var mug = factory.Prices.Add("Mug", 1250);
        factory.Cart.Set(userId, new CartLine(mug, 2));
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Jwt.CreateToken(userId, "customer"));
        return (client, mug, userId);
    }

    private static async Task<Guid> CheckoutAsync(HttpClient client)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/orders/checkout");
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CheckoutResponse>())!.OrderId;
    }

    private async Task<Guid> ReservingAsync(HttpClient client)
    {
        var orderId = await CheckoutAsync(client);
        await factory.WaitForStatusAsync(orderId, OrderStatus.ReservingStock);
        return orderId;
    }

    // The saga's messages leave through the outbox, which the harness logs only as raw bytes, so
    // we check what the stand-in consumers (Fakes.cs) received instead. Same for "published".
    private Task<T> SentAsync<T>(Guid orderId) where T : class => ReceivedAsync<T>(Harness, orderId);
    private Task<T> PublishedAsync<T>(Guid orderId) where T : class => ReceivedAsync<T>(Harness, orderId);

    internal static Task<T> ReceivedAsync<T>(ITestHarness harness, Guid orderId) where T : class =>
        harness.ConsumedAsync<T>(m => OrderIdOf(m) == orderId);

    internal static Guid OrderIdOf(object message) => message switch
    {
        ReserveStock m => m.OrderId,
        ReleaseStock m => m.OrderId,
        OrderCancelled m => m.OrderId,
        _ => Guid.Empty,
    };
}

/// <summary>Same app with a 2-second payment timeout.</summary>
public class ShortPaymentTimeoutFactory : OrderApiFactory
{
    protected override TimeSpan PaymentTimeout => TimeSpan.FromSeconds(2);
}

public class PaymentTimeoutTests(ShortPaymentTimeoutFactory factory) : IClassFixture<ShortPaymentTimeoutFactory>
{
    [Fact]
    public async Task Unpaid_order_is_cancelled_after_the_timeout_and_its_stock_released()
    {
        var harness = factory.Services.GetRequiredService<ITestHarness>();
        var userId = Guid.NewGuid();
        factory.Cart.Set(userId, new CartLine(factory.Prices.Add("Lamp", 900), 1));
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Jwt.CreateToken(userId, "customer"));
        var request = new HttpRequestMessage(HttpMethod.Post, "/orders/checkout");
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var orderId = (await (await client.SendAsync(request)).Content.ReadFromJsonAsync<CheckoutResponse>())!.OrderId;
        await factory.WaitForStatusAsync(orderId, OrderStatus.ReservingStock);

        await harness.Bus.Publish(new StockReserved(orderId));
        await factory.WaitForStatusAsync(orderId, OrderStatus.AwaitingPayment);

        var order = await factory.WaitForStatusAsync(orderId, OrderStatus.Cancelled, seconds: 20);
        Assert.Equal(CheckoutStateMachine.PaymentTimeoutReason, order.CancelReason);
        await CheckoutSagaTests.ReceivedAsync<ReleaseStock>(harness, orderId);
    }
}
