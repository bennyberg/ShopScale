using MassTransit;
using Microsoft.Extensions.Options;
using ShopScale.Contracts.Orders;
using ShopScale.Contracts.Stock;
using ShopScale.OrderService.Data;
using ShopScale.OrderService.Domain;

namespace ShopScale.OrderService.Checkout.Saga;

/// <summary>
/// The checkout saga (DESIGN.md §7): a state machine that reacts to messages for one order.
///
///   Submitted ──OrderSubmitted──▶ ReservingStock ──StockReserved──▶ AwaitingPayment ──(2c: PaymentSucceeded)──▶ Confirmed
///                                      │                                  │
///                     StockReservationFailed / cancel          timeout / cancel: ReleaseStock
///                                      ▼                                  ▼
///                                  Cancelled ◀────────────────────────────┘
///
/// Rules that keep it correct with at-least-once, unordered delivery:
///  - The saga row is locked while a message is handled (D50), so two messages for one order
///    run one after the other.
///  - The saga changes Order.Status only through the Order's own methods (D47), in the same
///    transaction as the saga row and any outgoing messages (outbox).
///  - Every state lists the late or repeated messages it ignores; nothing is left to chance.
///  - Cancelled while stock is still being reserved: if the reservation succeeds anyway, the
///    stock is released when that reply arrives (D49).
///
/// Payment arrives in 2c. Until then AwaitingPayment can only time out or be cancelled.
/// </summary>
public class CheckoutStateMachine : MassTransitStateMachine<CheckoutState>
{
    public const string OutOfStockReason = "Out of stock";
    public const string PaymentTimeoutReason = "Payment was not received in time";

    public State ReservingStock { get; private set; } = null!;
    public State AwaitingPayment { get; private set; } = null!;
    public State Cancelled { get; private set; } = null!;

    public Event<OrderSubmitted> OrderSubmitted { get; private set; } = null!;
    public Event<OrderCancellationRequested> CancellationRequested { get; private set; } = null!;
    public Event<StockReserved> StockReserved { get; private set; } = null!;
    public Event<StockReservationFailed> StockReservationFailed { get; private set; } = null!;

    public Schedule<CheckoutState, PaymentTimeoutExpired> PaymentTimeout { get; private set; } = null!;

    public CheckoutStateMachine(IOptions<CheckoutOptions> options)
    {
        InstanceState(x => x.CurrentState);

        Event(() => OrderSubmitted, e => e.CorrelateById(m => m.Message.OrderId));
        Event(() => CancellationRequested, e => e.CorrelateById(m => m.Message.OrderId));
        Event(() => StockReserved, e => e.CorrelateById(m => m.Message.OrderId));
        Event(() => StockReservationFailed, e => e.CorrelateById(m => m.Message.OrderId));

        Schedule(() => PaymentTimeout, x => x.PaymentTimeoutTokenId, s =>
        {
            s.Delay = options.Value.PaymentTimeout;
            s.Received = r => r.CorrelateById(m => m.Message.OrderId);
        });

        Initially(
            When(OrderSubmitted)
                .ThenAsync(ctx => UpdateOrderAsync(ctx, (order, now) => order.TryStartReservingStock(now)))
                .Send(StockQueue.Address, ctx => new ReserveStock(ctx.Message.OrderId, ctx.Message.Items))
                .TransitionTo(ReservingStock),
            // The customer cancelled before the saga even started: nothing was reserved yet.
            When(CancellationRequested)
                .ThenAsync(ctx => CancelOrderAsync(ctx, ctx.Message.Reason))
                .TransitionTo(Cancelled));

        During(ReservingStock,
            When(StockReserved)
                .ThenAsync(ctx => UpdateOrderAsync(ctx, (order, now) => order.TryAwaitPayment(now)))
                .Schedule(PaymentTimeout, ctx => new PaymentTimeoutExpired(ctx.Saga.CorrelationId))
                // 2c: send CreatePayment here.
                .TransitionTo(AwaitingPayment),
            When(StockReservationFailed)
                .ThenAsync(ctx => CancelOrderAsync(ctx, OutOfStockReason))
                .TransitionTo(Cancelled),
            // Cancel now; the stock reply is still on its way and is handled in Cancelled (D49).
            When(CancellationRequested)
                .ThenAsync(ctx => CancelOrderAsync(ctx, ctx.Message.Reason))
                .TransitionTo(Cancelled),
            Ignore(OrderSubmitted));

        During(AwaitingPayment,
            When(PaymentTimeout.Received)
                .Send(StockQueue.Address, ctx => new ReleaseStock(ctx.Saga.CorrelationId))
                .ThenAsync(ctx => CancelOrderAsync(ctx, PaymentTimeoutReason))
                .TransitionTo(Cancelled),
            When(CancellationRequested)
                .Unschedule(PaymentTimeout)
                .Send(StockQueue.Address, ctx => new ReleaseStock(ctx.Saga.CorrelationId))
                .ThenAsync(ctx => CancelOrderAsync(ctx, ctx.Message.Reason))
                .TransitionTo(Cancelled),
            Ignore(OrderSubmitted),
            Ignore(StockReserved),           // duplicate reply
            Ignore(StockReservationFailed)); // can't follow a success in practice; never fault on it

        During(Cancelled,
            // The reservation went through after the order was cancelled (or this is a duplicate
            // reply): give the stock back. Releasing twice is a no-op in Product.
            When(StockReserved)
                .Send(StockQueue.Address, ctx => new ReleaseStock(ctx.Saga.CorrelationId)),
            Ignore(StockReservationFailed),
            Ignore(OrderSubmitted),
            Ignore(CancellationRequested),
            Ignore(PaymentTimeout.Received));
    }

    /// <summary>
    /// Loads the order with the same DbContext the saga row uses, so both are saved in one
    /// transaction after the step finishes. Returns the order if the change was allowed.
    /// </summary>
    private static async Task<Order?> UpdateOrderAsync<T>(BehaviorContext<CheckoutState, T> ctx, Func<Order, DateTimeOffset, bool> change)
        where T : class
    {
        var db = ctx.GetServiceOrCreateInstance<OrderDbContext>();
        var now = ctx.GetServiceOrCreateInstance<TimeProvider>().GetUtcNow();
        var order = await db.Orders.FindAsync([ctx.Saga.CorrelationId], ctx.CancellationToken)
            ?? throw new InvalidOperationException($"Order {ctx.Saga.CorrelationId} not found for its checkout saga.");

        if (ctx.Saga.CreatedAt == default)
            ctx.Saga.CreatedAt = now;
        ctx.Saga.UpdatedAt = now;

        if (change(order, now))
            return order;

        ctx.GetServiceOrCreateInstance<ILogger<CheckoutStateMachine>>().LogWarning(
            "Order {OrderId} in status {Status} refused the saga step for {Message}", order.Id, order.Status, typeof(T).Name);
        return null;
    }

    private static async Task CancelOrderAsync<T>(BehaviorContext<CheckoutState, T> ctx, string reason) where T : class
    {
        var order = await UpdateOrderAsync(ctx, (order, now) => order.TryCancel(reason, now));
        // Published through the outbox, with the status change: for Notification (2d) and anyone else.
        if (order is not null)
            await ctx.Publish(new OrderCancelled(order.Id, order.UserId, reason));
    }
}
