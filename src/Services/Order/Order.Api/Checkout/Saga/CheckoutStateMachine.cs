using MassTransit;
using Microsoft.Extensions.Options;
using ShopScale.Contracts.Cart;
using ShopScale.Contracts.Orders;
using ShopScale.Contracts.Payments;
using ShopScale.Contracts.Stock;
using ShopScale.OrderService.Data;
using ShopScale.OrderService.Domain;

namespace ShopScale.OrderService.Checkout.Saga;

/// <summary>
/// The checkout saga (DESIGN.md §7): a state machine that reacts to messages for one order.
///
///   Submitted ──OrderSubmitted──▶ ReservingStock ──StockReserved──▶ AwaitingPayment ──PaymentSucceeded──▶ Confirmed
///                                      │             (CreatePayment)      │                (CommitStock, ClearCart)
///                     StockReservationFailed / cancel     PaymentFailed / timeout / cancel:
///                                      │                  CancelPayment + ReleaseStock
///                                      ▼                                  ▼
///                                  Cancelled ◀────────────────────────────┘   (late PaymentSucceeded → RefundPayment)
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
/// </summary>
public class CheckoutStateMachine : MassTransitStateMachine<CheckoutState>
{
    public const string OutOfStockReason = "Out of stock";
    public const string PaymentTimeoutReason = "Payment was not received in time";
    public const string PaymentFailedReasonPrefix = "Payment failed: ";

    public State ReservingStock { get; private set; } = null!;
    public State AwaitingPayment { get; private set; } = null!;
    public State Confirmed { get; private set; } = null!;
    public State Cancelled { get; private set; } = null!;

    public Event<OrderSubmitted> OrderSubmitted { get; private set; } = null!;
    public Event<OrderCancellationRequested> CancellationRequested { get; private set; } = null!;
    public Event<StockReserved> StockReserved { get; private set; } = null!;
    public Event<StockReservationFailed> StockReservationFailed { get; private set; } = null!;
    public Event<PaymentSucceeded> PaymentSucceeded { get; private set; } = null!;
    public Event<PaymentFailed> PaymentFailed { get; private set; } = null!;

    public Schedule<CheckoutState, PaymentTimeoutExpired> PaymentTimeout { get; private set; } = null!;

    public CheckoutStateMachine(IOptions<CheckoutOptions> options)
    {
        InstanceState(x => x.CurrentState);

        Event(() => OrderSubmitted, e => e.CorrelateById(m => m.Message.OrderId));
        Event(() => CancellationRequested, e => e.CorrelateById(m => m.Message.OrderId));
        Event(() => StockReserved, e => e.CorrelateById(m => m.Message.OrderId));
        Event(() => StockReservationFailed, e => e.CorrelateById(m => m.Message.OrderId));
        Event(() => PaymentSucceeded, e => e.CorrelateById(m => m.Message.OrderId));
        Event(() => PaymentFailed, e => e.CorrelateById(m => m.Message.OrderId));

        Schedule(() => PaymentTimeout, x => x.PaymentTimeoutTokenId, s =>
        {
            s.Delay = options.Value.PaymentTimeout;
            s.Received = r => r.CorrelateById(m => m.Message.OrderId);
        });

        Initially(
            When(OrderSubmitted)
                .ThenAsync(ctx => UpdateOrderAsync(ctx, (order, now) => order.TryStartReservingStock(now)))
                .Then(ctx => Metrics(ctx).Started())
                .Send(StockQueue.Address, ctx => new ReserveStock(ctx.Message.OrderId, ctx.Message.Items))
                .TransitionTo(ReservingStock),
            // The customer cancelled before the saga even started: nothing was reserved yet.
            When(CancellationRequested)
                .ThenAsync(ctx => CancelOrderAsync(ctx, ctx.Message.Reason))
                .TransitionTo(Cancelled));

        During(ReservingStock,
            When(StockReserved)
                .ThenAsync(RequestPaymentAsync)
                .Schedule(PaymentTimeout, ctx => new PaymentTimeoutExpired(ctx.Saga.CorrelationId))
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
            When(PaymentSucceeded)
                .Unschedule(PaymentTimeout)
                .ThenAsync(ConfirmOrderAsync)
                .TransitionTo(Confirmed),
            // CancelPayment too: Stripe would let the customer retry the card on the same
            // PaymentIntent, paying for an order that is already cancelled (D56).
            When(PaymentFailed)
                .Unschedule(PaymentTimeout)
                .Send(PaymentQueue.Address, ctx => new CancelPayment(ctx.Saga.CorrelationId))
                .Send(StockQueue.Address, ctx => new ReleaseStock(ctx.Saga.CorrelationId))
                .ThenAsync(ctx => CancelOrderAsync(ctx, PaymentFailedReasonPrefix + ctx.Message.Reason))
                .TransitionTo(Cancelled),
            When(PaymentTimeout.Received)
                .Send(PaymentQueue.Address, ctx => new CancelPayment(ctx.Saga.CorrelationId))
                .Send(StockQueue.Address, ctx => new ReleaseStock(ctx.Saga.CorrelationId))
                .ThenAsync(ctx => CancelOrderAsync(ctx, PaymentTimeoutReason))
                .TransitionTo(Cancelled),
            When(CancellationRequested)
                .Unschedule(PaymentTimeout)
                .Send(PaymentQueue.Address, ctx => new CancelPayment(ctx.Saga.CorrelationId))
                .Send(StockQueue.Address, ctx => new ReleaseStock(ctx.Saga.CorrelationId))
                .ThenAsync(ctx => CancelOrderAsync(ctx, ctx.Message.Reason))
                .TransitionTo(Cancelled),
            Ignore(OrderSubmitted),
            Ignore(StockReserved),           // duplicate reply
            Ignore(StockReservationFailed)); // can't follow a success in practice; never fault on it

        During(Confirmed,
            Ignore(PaymentSucceeded),        // duplicate
            Ignore(PaymentFailed),           // an earlier decline, delivered late
            Ignore(StockReserved),
            Ignore(StockReservationFailed),
            Ignore(OrderSubmitted),
            Ignore(CancellationRequested),   // the API already refuses it (409)
            Ignore(PaymentTimeout.Received));

        During(Cancelled,
            // The reservation went through after the order was cancelled (or this is a duplicate
            // reply): give the stock back. Releasing twice is a no-op in Product.
            When(StockReserved)
                .Send(StockQueue.Address, ctx => new ReleaseStock(ctx.Saga.CorrelationId)),
            // Money arrived for a cancelled order (paid just before a timeout or cancel): refund it (§7).
            When(PaymentSucceeded)
                .Send(PaymentQueue.Address, ctx => new RefundPayment(ctx.Saga.CorrelationId))
                .Then(ctx => Metrics(ctx).Refunded()),
            Ignore(PaymentFailed),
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

    /// <summary>Stock is held: ask Payment to create the payment for the order's total.</summary>
    private static async Task RequestPaymentAsync(BehaviorContext<CheckoutState, StockReserved> ctx)
    {
        var order = await UpdateOrderAsync(ctx, (order, now) => order.TryAwaitPayment(now));
        if (order is null)
            return;
        var payment = await ctx.GetSendEndpoint(PaymentQueue.Address);
        await payment.Send(new CreatePayment(order.Id, order.UserId, order.TotalCents, order.Currency), ctx.CancellationToken);
    }

    /// <summary>Paid: sell the reserved stock, take the bought items out of the cart (D8), announce it.</summary>
    private static async Task ConfirmOrderAsync(BehaviorContext<CheckoutState, PaymentSucceeded> ctx)
    {
        var order = await UpdateOrderAsync(ctx, (order, now) => order.TryConfirm(now));
        if (order is null)
            return;

        var stock = await ctx.GetSendEndpoint(StockQueue.Address);
        await stock.Send(new CommitStock(order.Id), ctx.CancellationToken);

        var cart = await ctx.GetSendEndpoint(CartQueue.Address);
        await cart.Send(new ClearCart(order.Id, order.UserId,
            order.Lines.Select(l => new CartItem(l.ProductId, l.Qty)).ToList()), ctx.CancellationToken);

        await ctx.Publish(new OrderConfirmed(order.Id, order.UserId, order.TotalCents, order.Currency,
            order.Lines.Select(l => new OrderConfirmedItem(l.ProductId, l.Name, l.Qty, l.UnitPriceCents)).ToList()),
            ctx.CancellationToken);
        Metrics(ctx).Confirmed();
    }

    private static async Task CancelOrderAsync<T>(BehaviorContext<CheckoutState, T> ctx, string reason) where T : class
    {
        var order = await UpdateOrderAsync(ctx, (order, now) => order.TryCancel(reason, now));
        // Published through the outbox, with the status change: for Notification (2d) and anyone else.
        if (order is not null)
        {
            await ctx.Publish(new OrderCancelled(order.Id, order.UserId, reason));
            Metrics(ctx).Cancelled(reason);
        }
    }

    private static CheckoutMetrics Metrics(SagaConsumeContext<CheckoutState> ctx) => ctx.GetServiceOrCreateInstance<CheckoutMetrics>();
}
