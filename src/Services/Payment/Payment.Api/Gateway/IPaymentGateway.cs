namespace ShopScale.PaymentService.Gateway;

public record GatewayIntent(string Id, string ClientSecret);

public enum CancelResult { Cancelled, AlreadySucceeded }

/// <summary>
/// The payment provider (D53): Stripe when keys are configured, otherwise the fake. Every call is
/// safe to repeat for the same order (Stripe idempotency keys), because commands can arrive twice.
/// </summary>
public interface IPaymentGateway
{
    /// <summary>"stripe" or "fake".</summary>
    string Name { get; }

    Task<GatewayIntent> CreateIntentAsync(Guid orderId, long amountCents, string currency, CancellationToken ct);

    /// <summary>Stops the intent from being paid. AlreadySucceeded if the customer paid first.</summary>
    Task<CancelResult> CancelIntentAsync(Guid orderId, string intentId, CancellationToken ct);

    Task RefundAsync(Guid orderId, string intentId, CancellationToken ct);
}
