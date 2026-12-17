namespace ShopScale.PaymentService.Domain;

public enum PaymentStatus { Pending, Succeeded, Failed, Cancelled, Refunded }

/// <summary>
/// The payment for one order (DESIGN.md §6.5), keyed by OrderId so every command about an order
/// finds the same row. The status rules live here.
/// </summary>
public class Payment
{
    private Payment() { } // for EF Core

    public Guid OrderId { get; private set; }
    public Guid UserId { get; private set; }
    public long AmountCents { get; private set; }
    public string Currency { get; private set; } = "";

    /// <summary>"stripe" or "fake" (D53).</summary>
    public string Provider { get; private set; } = "";

    /// <summary>The Stripe PaymentIntent id (pi_...). Null for a payment cancelled before it was created.</summary>
    public string? ProviderPaymentId { get; private set; }

    /// <summary>Handed to the customer's browser, which confirms the card with Stripe.js.</summary>
    public string? ClientSecret { get; private set; }

    public PaymentStatus Status { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>
    /// The checkout's trace context (W3C traceparent) when the payment was created. The outcome
    /// arrives later in a trace of its own; it links back to this one (D61).
    /// </summary>
    public string? CheckoutTraceParent { get; private set; }

    /// <summary>Concurrency token (Postgres xmin): a webhook and a cancel can't both win.</summary>
    public uint RowVersion { get; private set; }

    public static Payment Create(Guid orderId, Guid userId, long amountCents, string currency,
        string provider, string providerPaymentId, string clientSecret, DateTimeOffset now, string? checkoutTraceParent = null) => new()
    {
        OrderId = orderId, UserId = userId, AmountCents = amountCents, Currency = currency,
        Provider = provider, ProviderPaymentId = providerPaymentId, ClientSecret = clientSecret,
        CheckoutTraceParent = checkoutTraceParent,
        Status = PaymentStatus.Pending, CreatedAt = now, UpdatedAt = now,
    };

    /// <summary>CancelPayment arrived before CreatePayment: remember it, so no payment is created later.</summary>
    public static Payment CancelledBeforeCreated(Guid orderId, DateTimeOffset now) => new()
    {
        OrderId = orderId, Status = PaymentStatus.Cancelled, CreatedAt = now, UpdatedAt = now,
    };

    /// <summary>
    /// Pending → Succeeded, and also Failed → Succeeded: after a decline Stripe lets the card be
    /// retried, and money taken must always be reported, so the order can refund it (D56).
    /// </summary>
    public bool TryMarkSucceeded(DateTimeOffset now) => TryMove([PaymentStatus.Pending, PaymentStatus.Failed], PaymentStatus.Succeeded, now);

    public bool TryMarkFailed(string reason, DateTimeOffset now)
    {
        if (!TryMove([PaymentStatus.Pending], PaymentStatus.Failed, now))
            return false;
        FailureReason = reason;
        return true;
    }

    public bool TryMarkCancelled(DateTimeOffset now) => TryMove([PaymentStatus.Pending, PaymentStatus.Failed], PaymentStatus.Cancelled, now);

    public bool TryMarkRefunded(DateTimeOffset now) => TryMove([PaymentStatus.Succeeded], PaymentStatus.Refunded, now);

    private bool TryMove(PaymentStatus[] from, PaymentStatus to, DateTimeOffset now)
    {
        if (!from.Contains(Status))
            return false;
        Status = to;
        UpdatedAt = now;
        return true;
    }
}
