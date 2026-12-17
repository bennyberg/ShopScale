namespace ShopScale.Contracts.Payments;

/// <summary>Where the payment commands go: the Payment service's command queue (DESIGN.md §8).</summary>
public static class PaymentQueue
{
    public const string Name = "payment-commands";
    public static readonly Uri Address = new($"queue:{Name}");
}

// ---------- commands: Order -> Payment ----------

/// <summary>Create the payment (a Stripe PaymentIntent) for an order. Repeating it changes nothing.</summary>
public record CreatePayment(Guid OrderId, Guid UserId, long AmountCents, string Currency) : IOrderMessage;

/// <summary>The order was cancelled: make sure the payment can no longer succeed. No-op if already final.</summary>
public record CancelPayment(Guid OrderId) : IOrderMessage;

/// <summary>The payment succeeded but the order was already cancelled: give the money back.</summary>
public record RefundPayment(Guid OrderId) : IOrderMessage;

// ---------- replies: Payment -> Order ----------

public record PaymentSucceeded(Guid OrderId, string PaymentId) : IOrderMessage;

public record PaymentFailed(Guid OrderId, string Reason) : IOrderMessage;
