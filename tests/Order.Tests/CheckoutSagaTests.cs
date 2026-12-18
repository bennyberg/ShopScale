using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using ShopScale.Contracts;
using ShopScale.Contracts.Cart;
using ShopScale.Contracts.Orders;
using ShopScale.Contracts.Payments;
using ShopScale.Contracts.Stock;
using ShopScale.OrderService.Checkout;
using ShopScale.OrderService.Checkout.Saga;
using ShopScale.OrderService.Contracts;
using ShopScale.OrderService.Data;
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
        await SentAsync<CancelPayment>(orderId);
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

    // ---------- payment (2c) ----------

    [Fact]
    public async Task Reserved_stock_asks_payment_for_the_order_total()
    {
        var (client, _, userId) = NewCustomer();
        var orderId = await AwaitingPaymentAsync(client);

        var create = await SentAsync<CreatePayment>(orderId);

        Assert.Equal((userId, 2 * 1250L, "USD"), (create.UserId, create.AmountCents, create.Currency));
    }

    [Fact]
    public async Task Successful_payment_confirms_commits_stock_clears_the_cart_and_announces_it()
    {
        var (client, mug, userId) = NewCustomer();
        var orderId = await AwaitingPaymentAsync(client);

        await Harness.Bus.Publish(new PaymentSucceeded(orderId, "pi_test"));

        await factory.WaitForStatusAsync(orderId, OrderStatus.Confirmed);
        await SentAsync<CommitStock>(orderId);
        var clear = await SentAsync<ClearCart>(orderId);
        Assert.Equal(userId, clear.UserId);
        Assert.Equal([new CartItem(mug, 2)], clear.Items);
        var confirmed = await PublishedAsync<OrderConfirmed>(orderId);
        Assert.Equal((2500L, "Mug", 2), (confirmed.TotalCents, confirmed.Items.Single().Name, confirmed.Items.Single().Qty));
    }

    [Fact]
    public async Task Failed_payment_cancels_releases_stock_and_closes_the_payment()
    {
        var (client, _, _) = NewCustomer();
        var orderId = await AwaitingPaymentAsync(client);

        await Harness.Bus.Publish(new PaymentFailed(orderId, "Your card was declined."));

        var order = await factory.WaitForStatusAsync(orderId, OrderStatus.Cancelled);
        Assert.Equal("Payment failed: Your card was declined.", order.CancelReason);
        await SentAsync<ReleaseStock>(orderId);
        await SentAsync<CancelPayment>(orderId); // D56: the card can't be retried on this intent
    }

    [Fact]
    public async Task Payment_that_succeeds_after_a_cancel_is_refunded()
    {
        var (client, _, _) = NewCustomer();
        var orderId = await AwaitingPaymentAsync(client);
        await client.PostAsync($"/orders/{orderId}/cancel", null);
        await factory.WaitForStatusAsync(orderId, OrderStatus.Cancelled);

        await Harness.Bus.Publish(new PaymentSucceeded(orderId, "pi_late"));

        await SentAsync<RefundPayment>(orderId);
        Assert.Equal(OrderStatus.Cancelled, (await factory.WaitForStatusAsync(orderId, OrderStatus.Cancelled)).Status);
    }

    [Fact]
    public async Task Confirmed_order_ignores_repeated_and_late_payment_replies()
    {
        var (client, _, _) = NewCustomer();
        var orderId = await AwaitingPaymentAsync(client);
        await Harness.Bus.Publish(new PaymentSucceeded(orderId, "pi_test"));
        await factory.WaitForStatusAsync(orderId, OrderStatus.Confirmed);

        await Harness.Bus.Publish(new PaymentSucceeded(orderId, "pi_test"));
        await Harness.Bus.Publish(new PaymentFailed(orderId, "late decline"));

        await Harness.ConsumedAsync<PaymentFailed>(m => m.OrderId == orderId);
        await Task.Delay(500);
        Assert.Equal(OrderStatus.Confirmed, (await factory.WaitForStatusAsync(orderId, OrderStatus.Confirmed)).Status);
        Assert.Equal(1, Harness.ConsumedCount<ClearCart>(m => m.OrderId == orderId)); // cart cleared once
    }

    [Fact]
    public async Task Confirmed_order_cannot_be_cancelled()
    {
        var (client, _, _) = NewCustomer();
        var orderId = await AwaitingPaymentAsync(client);
        await Harness.Bus.Publish(new PaymentSucceeded(orderId, "pi_test"));
        await factory.WaitForStatusAsync(orderId, OrderStatus.Confirmed);

        var response = await client.PostAsync($"/orders/{orderId}/cancel", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    // ---------- helpers ----------

    [Fact]
    public async Task Metrics_count_started_confirmed_and_cancelled_by_reason()
    {
        using var metrics = new MetricCapture(CheckoutMetrics.MeterName, factory.Services.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>());
        var paid = await AwaitingPaymentAsync(NewCustomer().Client);
        var declined = await AwaitingPaymentAsync(NewCustomer().Client);

        await Harness.Bus.Publish(new PaymentSucceeded(paid, "pi_test"));
        await Harness.Bus.Publish(new PaymentFailed(declined, "Your card was declined."));
        await factory.WaitForStatusAsync(paid, OrderStatus.Confirmed);
        await factory.WaitForStatusAsync(declined, OrderStatus.Cancelled);

        Assert.Equal(2, metrics.Sum("shopscale.checkout.started"));
        Assert.Equal(1, metrics.Sum("shopscale.checkout.confirmed"));
        Assert.Equal(1, metrics.Sum("shopscale.checkout.cancelled", "reason", "payment_failed"));
        Assert.Equal(1, metrics.Sum("shopscale.checkout.cancelled"));
    }

    [Fact]
    public async Task Gauge_reports_every_saga_state_from_the_database()
    {
        // Rows written straight into "CheckoutSaga": the test harness keeps the saga itself in
        // memory, but the sampler reads the table, as in production.
        using var metrics = new MetricCapture(CheckoutMetrics.MeterName, factory.Services.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
            db.Set<CheckoutState>().Where(x => true).ExecuteDelete();
            foreach (var state in new[] { "AwaitingPayment", "AwaitingPayment", "Confirmed" })
                db.Add(new CheckoutState { CorrelationId = Guid.NewGuid(), CurrentState = state, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        await factory.Services.GetRequiredService<CheckoutStateSampler>().RefreshAsync(CancellationToken.None);
        var byState = metrics.Observe("shopscale.checkout.sagas", "state");

        // Every state is reported, 0 included, so a dashboard shows 0 instead of "no data".
        Assert.Equal(new Dictionary<string, long> { ["ReservingStock"] = 0, ["AwaitingPayment"] = 2, ["Confirmed"] = 1, ["Cancelled"] = 0 }, byState);
    }

    [Fact]
    public void Every_counter_series_is_reported_at_zero_from_the_start()
    {
        // Prometheus can't see a series' first increment if its first sample is already 1.
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meterFactory = services.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>();
        using var metrics = new MetricCapture(CheckoutMetrics.MeterName, meterFactory);

        new CheckoutMetrics(meterFactory).ReportZeros();

        foreach (var counter in new[] { "shopscale.checkout.started", "shopscale.checkout.confirmed", "shopscale.checkout.refunds" })
            Assert.True(metrics.Reported(counter), counter);
        foreach (var reason in CheckoutMetrics.ReasonCategories)
            Assert.True(metrics.Reported("shopscale.checkout.cancelled", "reason", reason), reason);
    }

    [Theory]
    [InlineData(CheckoutStateMachine.OutOfStockReason, "out_of_stock")]
    [InlineData(CheckoutStateMachine.PaymentTimeoutReason, "payment_timeout")]
    [InlineData("Payment failed: Card declined", "payment_failed")]
    [InlineData("Cancelled by customer", "customer")]
    public void Cancel_reasons_become_a_few_fixed_label_values(string reason, string category) =>
        Assert.Equal(category, CheckoutMetrics.ReasonCategory(reason));

    private async Task<Guid> AwaitingPaymentAsync(HttpClient client)
    {
        var orderId = await ReservingAsync(client);
        await Harness.Bus.Publish(new StockReserved(orderId));
        await factory.WaitForStatusAsync(orderId, OrderStatus.AwaitingPayment);
        return orderId;
    }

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

    internal static Guid OrderIdOf(object message) => message is IOrderMessage m ? m.OrderId : Guid.Empty;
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
        await CheckoutSagaTests.ReceivedAsync<CancelPayment>(harness, orderId);
    }
}
